namespace LlamaShears.Core.Provider;

public sealed class ModelConcurrencyLimit
{
    public string Model { get; set; } = string.Empty;

    // 0 = unlimited.
    public int MaxConcurrent { get; set; }
}
