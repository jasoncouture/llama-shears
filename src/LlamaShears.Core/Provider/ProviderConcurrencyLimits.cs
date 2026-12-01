namespace LlamaShears.Core.Provider;

public sealed class ProviderConcurrencyLimits
{
    // 0 = unlimited.
    public int MaxConcurrent { get; set; }

    // A list rather than a map keyed by model name: model names such as
    // `qwen3:32b` contain the configuration key separator.
    public List<ModelConcurrencyLimit> ModelLimits { get; set; } = [];
}
