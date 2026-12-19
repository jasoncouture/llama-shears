using LlamaShears.Core.Abstractions.Common;
using LlamaShears.Core.Abstractions.Provider;
using LlamaShears.Core.Provider;
using LlamaShears.UnitTests.Memory;
using Microsoft.Extensions.Options;

namespace LlamaShears.UnitTests.Provider;

public sealed class ConcurrencyLimitedEmbeddingModelTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private static readonly CompositeIdentity _chatModel = new("OLLAMA", "llama3.1:latest");
    private static readonly CompositeIdentity _embeddingModel = new("OLLAMA", "nomic-embed-text:latest");
    private static readonly ModelPrompt _prompt = new([new ModelTurn(ModelRole.User, "hi", DateTimeOffset.UnixEpoch)]);

    [Test]
    public async Task EmbedWaitsForAChatStreamHoldingTheProviderSlot()
    {
        var limiter = NewLimiter("ollama", maxConcurrent: 1);
        ILanguageModel chat = new ConcurrencyLimitedLanguageModel(new OneFragmentLanguageModel(), _chatModel, limiter);
        var inner = new CountingEmbeddingModel();
        IEmbeddingModel embedding = new ConcurrencyLimitedEmbeddingModel(inner, _embeddingModel, limiter);
        using var cts = new CancellationTokenSource(_timeout);

        var stream = chat.PromptAsync(_prompt, null, cts.Token).GetAsyncEnumerator(cts.Token);
        await Assert.That(await stream.MoveNextAsync()).IsTrue();

        var embed = embedding.EmbedAsync("text", cts.Token).AsTask();

        await Assert.That(embed.IsCompleted).IsFalse();
        await Assert.That(inner.Calls).IsEqualTo(0);

        await stream.DisposeAsync();

        var vector = await embed.WaitAsync(cts.Token);
        await Assert.That(vector.Length).IsEqualTo(CountingEmbeddingModel.Dimensions);
        await Assert.That(inner.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task SlotIsReleasedWhenTheEmbedCallReturns()
    {
        var limiter = NewLimiter("ollama", maxConcurrent: 1);
        var inner = new CountingEmbeddingModel();
        IEmbeddingModel embedding = new ConcurrencyLimitedEmbeddingModel(inner, _embeddingModel, limiter);
        using var cts = new CancellationTokenSource(_timeout);

        await embedding.EmbedAsync("first", cts.Token);
        await embedding.EmbedAsync("second", cts.Token).AsTask().WaitAsync(cts.Token);

        await Assert.That(inner.Calls).IsEqualTo(2);
    }

    [Test]
    public async Task MemoryStoreEmbedsThroughTheProviderLimit()
    {
        // The harness's embedding model is STUB/stub-embed; hold the only
        // STUB slot from the chat side and the store has to wait for it.
        var limiter = NewLimiter("stub", maxConcurrent: 1);
        using var h = MemoryTestHarness.Create(limiter: limiter);
        using var cts = new CancellationTokenSource(_timeout);

        var chatLease = await limiter.AcquireAsync(new CompositeIdentity("STUB", "stub-chat"), cts.Token);
        var store = h.Service.StoreAsync(h.AgentId, "remember this", cts.Token).AsTask();

        await Task.Delay(TimeSpan.FromMilliseconds(100), cts.Token);
        await Assert.That(store.IsCompleted).IsFalse();

        chatLease.Dispose();

        var memory = await store.WaitAsync(cts.Token);
        await Assert.That(memory.RelativePath).StartsWith("memory/");
    }

    private static ModelConcurrencyLimiter NewLimiter(string provider, int maxConcurrent)
    {
        var options = new ProviderConcurrencyOptions
        {
            [provider] = new ProviderConcurrencyLimits { MaxConcurrent = maxConcurrent },
        };
        return new ModelConcurrencyLimiter(new StaticOptionsMonitor(options), TimeProvider.System);
    }

    private sealed class CountingEmbeddingModel : IEmbeddingModel
    {
        public const int Dimensions = 4;

        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public ValueTask<ReadOnlyMemory<float>> EmbedAsync(string text, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return ValueTask.FromResult<ReadOnlyMemory<float>>(new float[Dimensions]);
        }
    }

    private sealed class OneFragmentLanguageModel : ILanguageModel
    {
        public IAsyncEnumerable<IModelResponseFragment> PromptAsync(
            ModelPrompt prompt,
            PromptOptions? options,
            CancellationToken cancellationToken)
        {
            IModelResponseFragment[] fragments = [new TextFragment("a")];
            return fragments.ToAsyncEnumerable();
        }

        public ValueTask<int> EstimateAsync(ModelTurn turn, CancellationToken cancellationToken)
            => ValueTask.FromResult(0);
    }

    private sealed record TextFragment(string Content) : IModelTextResponse;

    private sealed class StaticOptionsMonitor : IOptionsMonitor<ProviderConcurrencyOptions>
    {
        public StaticOptionsMonitor(ProviderConcurrencyOptions value)
        {
            CurrentValue = value;
        }

        public ProviderConcurrencyOptions CurrentValue { get; }

        public ProviderConcurrencyOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<ProviderConcurrencyOptions, string?> listener) => null;
    }
}
