using LlamaShears.Core.Abstractions.Common;
using LlamaShears.Core.Provider;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace LlamaShears.UnitTests.Provider;

public sealed class ModelConcurrencyLimiterTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    private static readonly CompositeIdentity _llama = new("OLLAMA", "llama3.1:latest");
    private static readonly CompositeIdentity _qwen = new("OLLAMA", "qwen3:32b");
    private static readonly CompositeIdentity _remote = new("OPENAI", "gpt-oss");

    [Test]
    public async Task NoConfiguredLimitDoesNotQueue()
    {
        var limiter = NewLimiter(new ProviderConcurrencyOptions());

        var first = limiter.AcquireAsync(_llama, CancellationToken.None);
        var second = limiter.AcquireAsync(_llama, CancellationToken.None);

        await Assert.That(first.IsCompleted).IsTrue();
        await Assert.That(second.IsCompleted).IsTrue();
        (await first).Dispose();
        (await second).Dispose();
    }

    [Test]
    public async Task ProviderLimitQueuesAcrossModelsUntilLeaseIsDisposed()
    {
        var limiter = NewLimiter(Options(("ollama", 1, [])));

        var first = await limiter.AcquireAsync(_llama, CancellationToken.None);
        var second = limiter.AcquireAsync(_qwen, CancellationToken.None).AsTask();
        var otherProvider = limiter.AcquireAsync(_remote, CancellationToken.None);

        await Assert.That(second.IsCompleted).IsFalse();
        await Assert.That(otherProvider.IsCompleted).IsTrue();
        (await otherProvider).Dispose();

        first.Dispose();
        using var cts = new CancellationTokenSource(_timeout);
        (await second.WaitAsync(cts.Token)).Dispose();
    }

    [Test]
    public async Task ModelLimitOnlyQueuesThatModel()
    {
        var limiter = NewLimiter(Options(("Ollama", 0, [("qwen3:32b", 1)])));

        var first = await limiter.AcquireAsync(_qwen, CancellationToken.None);
        var sameModel = limiter.AcquireAsync(_qwen, CancellationToken.None).AsTask();
        var otherModel = limiter.AcquireAsync(_llama, CancellationToken.None);

        await Assert.That(sameModel.IsCompleted).IsFalse();
        await Assert.That(otherModel.IsCompleted).IsTrue();
        (await otherModel).Dispose();

        first.Dispose();
        using var cts = new CancellationTokenSource(_timeout);
        (await sameModel.WaitAsync(cts.Token)).Dispose();
    }

    [Test]
    public async Task WaitersAreServedInArrivalOrder()
    {
        var limiter = NewLimiter(Options(("Ollama", 1, [])));

        var holder = await limiter.AcquireAsync(_llama, CancellationToken.None);
        var second = limiter.AcquireAsync(_llama, CancellationToken.None).AsTask();
        var third = limiter.AcquireAsync(_qwen, CancellationToken.None).AsTask();

        holder.Dispose();
        using var cts = new CancellationTokenSource(_timeout);
        var secondLease = await second.WaitAsync(cts.Token);
        await Assert.That(third.IsCompleted).IsFalse();

        secondLease.Dispose();
        (await third.WaitAsync(cts.Token)).Dispose();
    }

    [Test]
    public async Task CancellingAWaiterThrowsAndReturnsItsModelSlot()
    {
        // qwen has its own limit of 1 and the provider has a limit of 1.
        // The cancelled request takes the qwen slot, then queues on the
        // provider; cancelling it must hand the qwen slot back.
        var limiter = NewLimiter(Options(("Ollama", 1, [("qwen3:32b", 1)])));
        var providerHolder = await limiter.AcquireAsync(_llama, CancellationToken.None);

        using var waiterCts = new CancellationTokenSource();
        var cancelled = limiter.AcquireAsync(_qwen, waiterCts.Token).AsTask();
        await Assert.That(cancelled.IsCompleted).IsFalse();

        await waiterCts.CancelAsync();
        await Assert.That(async () => await cancelled).Throws<OperationCanceledException>();

        var next = limiter.AcquireAsync(_qwen, CancellationToken.None).AsTask();
        providerHolder.Dispose();
        using var cts = new CancellationTokenSource(_timeout);
        (await next.WaitAsync(cts.Token)).Dispose();
    }

    [Test]
    public async Task DisposingALeaseTwiceReleasesOnce()
    {
        var limiter = NewLimiter(Options(("Ollama", 1, [])));

        var first = await limiter.AcquireAsync(_llama, CancellationToken.None);
        first.Dispose();
        first.Dispose();

        var second = await limiter.AcquireAsync(_llama, CancellationToken.None);
        var third = limiter.AcquireAsync(_llama, CancellationToken.None);

        await Assert.That(third.IsCompleted).IsFalse();
        second.Dispose();
        using var cts = new CancellationTokenSource(_timeout);
        (await third.AsTask().WaitAsync(cts.Token)).Dispose();
    }

    [Test]
    public async Task ChangedLimitAppliesToNewRequests()
    {
        var monitor = new MutableOptionsMonitor<ProviderConcurrencyOptions>(Options(("Ollama", 1, [])));
        IModelConcurrencyLimiter limiter = new ModelConcurrencyLimiter(monitor, TimeProvider.System);

        var holder = await limiter.AcquireAsync(_llama, CancellationToken.None);
        var queued = limiter.AcquireAsync(_llama, CancellationToken.None);
        await Assert.That(queued.IsCompleted).IsFalse();

        monitor.Set(Options(("Ollama", 2, [])));
        var afterRaise = limiter.AcquireAsync(_llama, CancellationToken.None);

        await Assert.That(afterRaise.IsCompleted).IsTrue();

        holder.Dispose();
        using var cts = new CancellationTokenSource(_timeout);
        (await queued.AsTask().WaitAsync(cts.Token)).Dispose();
        (await afterRaise).Dispose();
    }

    [Test]
    public async Task BindsFromProvidersSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Providers:Ollama:BaseUri"] = "http://localhost:11434/",
                ["Providers:Ollama:MaxConcurrent"] = "2",
                ["Providers:Ollama:ModelLimits:0:Model"] = "qwen3:32b",
                ["Providers:Ollama:ModelLimits:0:MaxConcurrent"] = "1",
                ["Providers:OpenAI:BaseUri"] = "http://localhost:8080/",
            })
            .Build();
        var options = new ProviderConcurrencyOptions();

        configuration.GetSection("Providers").Bind(options);

        await Assert.That(options["OLLAMA"].MaxConcurrent).IsEqualTo(2);
        await Assert.That(options["OLLAMA"].ModelLimits.Count).IsEqualTo(1);
        await Assert.That(options["OLLAMA"].ModelLimits[0].Model).IsEqualTo("qwen3:32b");
        await Assert.That(options["OLLAMA"].ModelLimits[0].MaxConcurrent).IsEqualTo(1);
        await Assert.That(options["openai"].MaxConcurrent).IsEqualTo(0);
    }

    private static IModelConcurrencyLimiter NewLimiter(ProviderConcurrencyOptions options)
        => new ModelConcurrencyLimiter(new MutableOptionsMonitor<ProviderConcurrencyOptions>(options), TimeProvider.System);

    private static ProviderConcurrencyOptions Options(
        params (string Provider, int MaxConcurrent, (string Model, int MaxConcurrent)[] Models)[] providers)
    {
        var options = new ProviderConcurrencyOptions();
        foreach (var (provider, max, models) in providers)
        {
            options[provider] = new ProviderConcurrencyLimits
            {
                MaxConcurrent = max,
                ModelLimits = [.. models.Select(m => new ModelConcurrencyLimit { Model = m.Model, MaxConcurrent = m.MaxConcurrent })],
            };
        }
        return options;
    }

    private sealed class MutableOptionsMonitor<TOptions> : IOptionsMonitor<TOptions>
    {
        private TOptions _value;

        public MutableOptionsMonitor(TOptions initial)
        {
            _value = initial;
        }

        public TOptions CurrentValue => _value;

        public TOptions Get(string? name) => _value;

        public IDisposable? OnChange(Action<TOptions, string?> listener) => null;

        public void Set(TOptions value) => _value = value;
    }
}
