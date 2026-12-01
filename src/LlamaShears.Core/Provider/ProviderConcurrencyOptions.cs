namespace LlamaShears.Core.Provider;

// Bound to the shared `Providers` section, keyed by provider name
// (e.g. `Providers:Ollama`). Only the concurrency keys are read here;
// every other key under a provider belongs to that provider's own options.
public sealed class ProviderConcurrencyOptions : Dictionary<string, ProviderConcurrencyLimits>
{
    public ProviderConcurrencyOptions()
        : base(StringComparer.OrdinalIgnoreCase)
    {
    }
}
