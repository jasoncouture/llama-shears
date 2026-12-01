using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using LlamaShears.Core.Abstractions.Common;
using Microsoft.Extensions.Options;

namespace LlamaShears.Core.Provider;

public sealed class ModelConcurrencyLimiter : IModelConcurrencyLimiter
{
    private static readonly Meter _meter = new(
        $"LlamaShears.Core.Provider.{nameof(ModelConcurrencyLimiter)}",
        typeof(ModelConcurrencyLimiter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    private static readonly UpDownCounter<long> _waiting = _meter.CreateUpDownCounter<long>(
        "llamashears.model.concurrency.waiting",
        unit: "{request}",
        description: "Model requests waiting for a provider or model concurrency slot.");

    private static readonly Histogram<double> _waitTime = _meter.CreateHistogram<double>(
        "llamashears.model.concurrency.wait_time",
        unit: "s",
        description: "Time a model request waited for a provider or model concurrency slot.");

    private readonly IOptionsMonitor<ProviderConcurrencyOptions> _options;
    private readonly TimeProvider _time;

    // Gates are keyed by name and replaced when the configured limit
    // changes. Requests already holding a slot release it on the gate they
    // acquired, so a reload never strands a slot; the old and new gates can
    // briefly overlap.
    private readonly ConcurrentDictionary<string, Gate> _providerGates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Gate> _modelGates = new(StringComparer.Ordinal);

    public ModelConcurrencyLimiter(IOptionsMonitor<ProviderConcurrencyOptions> options, TimeProvider time)
    {
        _options = options;
        _time = time;
    }

    public async ValueTask<IDisposable> AcquireAsync(CompositeIdentity model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);

        var limits = _options.CurrentValue.GetValueOrDefault(model.Provider);
        var modelLimit = limits?.ModelLimits.FirstOrDefault(l => string.Equals(l.Model, model.Model, StringComparison.Ordinal));

        // Provider names are case-insensitive, model names are not; the
        // provider never contains '/', so this key is unambiguous.
        var modelGate = GetGate(_modelGates, $"{model.Provider.ToUpperInvariant()}/{model.Model}", modelLimit?.MaxConcurrent ?? 0);
        var providerGate = GetGate(_providerGates, model.Provider, limits?.MaxConcurrent ?? 0);

        if (modelGate is null && providerGate is null)
        {
            return Lease.Unlimited;
        }

        var tags = new TagList
        {
            { "gen_ai.provider.name", model.Provider },
            { "gen_ai.request.model", model.ToString() },
        };
        var started = _time.GetTimestamp();
        _waiting.Add(1, tags);
        try
        {
            // Model before provider, always: a request never holds a
            // provider slot while it queues behind its own model's limit,
            // and the fixed order rules out lock-order inversion.
            if (modelGate is not null)
            {
                await modelGate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            if (providerGate is not null)
            {
                try
                {
                    await providerGate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The caller never receives a lease for the model slot
                    // taken above, so give it back before propagating.
                    modelGate?.Semaphore.Release();
                    throw;
                }
            }
        }
        finally
        {
            _waiting.Add(-1, tags);
        }
        _waitTime.Record(_time.GetElapsedTime(started).TotalSeconds, tags);

        return new Lease(modelGate, providerGate);
    }

    private static Gate? GetGate(ConcurrentDictionary<string, Gate> gates, string key, int limit)
    {
        if (limit <= 0)
        {
            return null;
        }
        return gates.AddOrUpdate(
            key,
            static (_, max) => new Gate(max),
            static (_, existing, max) => existing.Limit == max ? existing : new Gate(max),
            limit);
    }

    private sealed class Gate
    {
        public Gate(int limit)
        {
            Limit = limit;
            Semaphore = new SemaphoreSlim(limit, limit);
        }

        public int Limit { get; }

        public SemaphoreSlim Semaphore { get; }
    }

    private sealed class Lease : IDisposable
    {
        public static Lease Unlimited { get; } = new(null, null);

        private Gate? _model;
        private Gate? _provider;

        public Lease(Gate? model, Gate? provider)
        {
            _model = model;
            _provider = provider;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _provider, null)?.Semaphore.Release();
            Interlocked.Exchange(ref _model, null)?.Semaphore.Release();
        }
    }
}
