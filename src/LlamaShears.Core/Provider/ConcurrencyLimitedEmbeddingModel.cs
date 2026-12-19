using LlamaShears.Core.Abstractions.Common;
using LlamaShears.Core.Abstractions.Provider;

namespace LlamaShears.Core.Provider;

// Holds a provider/model concurrency slot for one EmbedAsync call. Shares
// the provider's slots with chat streams, so embeddings queue behind
// inference on the same backend instead of running beside it.
public sealed class ConcurrencyLimitedEmbeddingModel : IEmbeddingModel
{
    private readonly IEmbeddingModel _inner;
    private readonly CompositeIdentity _model;
    private readonly IModelConcurrencyLimiter _limiter;

    public ConcurrencyLimitedEmbeddingModel(
        IEmbeddingModel inner,
        CompositeIdentity model,
        IModelConcurrencyLimiter limiter)
    {
        _inner = inner;
        _model = model;
        _limiter = limiter;
    }

    public async ValueTask<ReadOnlyMemory<float>> EmbedAsync(string text, CancellationToken cancellationToken)
    {
        using var lease = await _limiter.AcquireAsync(_model, cancellationToken).ConfigureAwait(false);
        return await _inner.EmbedAsync(text, cancellationToken).ConfigureAwait(false);
    }
}
