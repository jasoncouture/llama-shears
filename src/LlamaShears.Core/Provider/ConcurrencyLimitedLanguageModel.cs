using System.Runtime.CompilerServices;
using LlamaShears.Core.Abstractions.Common;
using LlamaShears.Core.Abstractions.Provider;

namespace LlamaShears.Core.Provider;

// Holds a provider/model concurrency slot for the whole response stream:
// from the first MoveNextAsync until the enumerator is disposed.
public sealed class ConcurrencyLimitedLanguageModel : ILanguageModel
{
    private readonly ILanguageModel _inner;
    private readonly CompositeIdentity _model;
    private readonly IModelConcurrencyLimiter _limiter;

    public ConcurrencyLimitedLanguageModel(
        ILanguageModel inner,
        CompositeIdentity model,
        IModelConcurrencyLimiter limiter)
    {
        _inner = inner;
        _model = model;
        _limiter = limiter;
    }

    public async IAsyncEnumerable<IModelResponseFragment> PromptAsync(
        ModelPrompt prompt,
        PromptOptions? options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var lease = await _limiter.AcquireAsync(_model, cancellationToken).ConfigureAwait(false);
        await foreach (var fragment in _inner.PromptAsync(prompt, options, cancellationToken).ConfigureAwait(false))
        {
            yield return fragment;
        }
    }

    public ValueTask<int> EstimateAsync(ModelTurn turn, CancellationToken cancellationToken)
        => _inner.EstimateAsync(turn, cancellationToken);
}
