using LlamaShears.Core.Abstractions.Common;
using LlamaShears.Core.Abstractions.Provider;
using LlamaShears.Core.Provider;
using Microsoft.Extensions.Options;

namespace LlamaShears.UnitTests.Provider;

public sealed class ConcurrencyLimitedLanguageModelTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private static readonly CompositeIdentity _model = new("OLLAMA", "llama3.1:latest");
    private static readonly ModelPrompt _prompt = new([new ModelTurn(ModelRole.User, "hi", DateTimeOffset.UnixEpoch)]);

    [Test]
    public async Task SecondPromptDoesNotReachTheProviderUntilTheFirstStreamIsDisposed()
    {
        var inner = new CountingLanguageModel();
        var limiter = NewLimiter(maxConcurrent: 1);
        ILanguageModel first = new ConcurrencyLimitedLanguageModel(inner, _model, limiter);
        ILanguageModel second = new ConcurrencyLimitedLanguageModel(inner, _model, limiter);
        using var cts = new CancellationTokenSource(_timeout);

        var firstStream = first.PromptAsync(_prompt, null, cts.Token).GetAsyncEnumerator(cts.Token);
        await Assert.That(await firstStream.MoveNextAsync()).IsTrue();

        var secondStream = second.PromptAsync(_prompt, null, cts.Token).GetAsyncEnumerator(cts.Token);
        var secondMove = secondStream.MoveNextAsync().AsTask();

        await Assert.That(secondMove.IsCompleted).IsFalse();
        await Assert.That(inner.Calls).IsEqualTo(1);

        // Abandoning the stream part-way through still frees the slot.
        await firstStream.DisposeAsync();

        await Assert.That(await secondMove.WaitAsync(cts.Token)).IsTrue();
        await Assert.That(inner.Calls).IsEqualTo(2);
        await secondStream.DisposeAsync();
    }

    [Test]
    public async Task StreamsEveryInnerFragment()
    {
        ILanguageModel model = new ConcurrencyLimitedLanguageModel(new CountingLanguageModel(), _model, NewLimiter(maxConcurrent: 1));
        var contents = new List<string>();

        await foreach (var fragment in model.PromptAsync(_prompt, null, CancellationToken.None))
        {
            contents.Add(((IModelTextResponse)fragment).Content);
        }

        await Assert.That(contents).IsEquivalentTo(["a", "b"]);
    }

    [Test]
    public async Task EstimateIsForwardedToTheInnerModel()
    {
        ILanguageModel model = new ConcurrencyLimitedLanguageModel(new CountingLanguageModel(), _model, NewLimiter(maxConcurrent: 1));

        var estimate = await model.EstimateAsync(_prompt.Turns[0], CancellationToken.None);

        await Assert.That(estimate).IsEqualTo(CountingLanguageModel.Estimate);
    }

    private static IModelConcurrencyLimiter NewLimiter(int maxConcurrent)
    {
        var options = new ProviderConcurrencyOptions
        {
            ["ollama"] = new ProviderConcurrencyLimits { MaxConcurrent = maxConcurrent },
        };
        return new ModelConcurrencyLimiter(new StaticOptionsMonitor(options), TimeProvider.System);
    }

    private sealed class CountingLanguageModel : ILanguageModel
    {
        public const int Estimate = 42;

        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public IAsyncEnumerable<IModelResponseFragment> PromptAsync(
            ModelPrompt prompt,
            PromptOptions? options,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            IModelResponseFragment[] fragments = [new TextFragment("a"), new TextFragment("b")];
            return fragments.ToAsyncEnumerable();
        }

        public ValueTask<int> EstimateAsync(ModelTurn turn, CancellationToken cancellationToken)
            => ValueTask.FromResult(Estimate);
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
