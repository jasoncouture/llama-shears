using LlamaShears.Core.Abstractions.Common;

namespace LlamaShears.Core.Provider;

/// <summary>
/// Caps how many requests may be in flight against one provider, and
/// against one model on that provider. Limits come from
/// <see cref="ProviderConcurrencyOptions"/>; 0 or unset is unlimited.
/// </summary>
public interface IModelConcurrencyLimiter
{
    /// <summary>
    /// Waits, in arrival order, for a slot on <paramref name="model"/> and
    /// on its provider. Dispose the returned lease to give both back.
    /// Cancelling while waiting throws and holds nothing.
    /// </summary>
    ValueTask<IDisposable> AcquireAsync(CompositeIdentity model, CancellationToken cancellationToken);
}
