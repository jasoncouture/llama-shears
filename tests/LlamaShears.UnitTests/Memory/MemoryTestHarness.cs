using LlamaShears.Core.Abstractions.Agent;
using LlamaShears.Core.Abstractions.Common;
using LlamaShears.Core.Abstractions.Provider;
using LlamaShears.Core.Memory;
using LlamaShears.Core.Provider;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace LlamaShears.UnitTests.Memory;

internal sealed class MemoryTestHarness : IDisposable
{
    private MemoryTestHarness(
        string root,
        string agentId,
        SqliteMemoryService service,
        FakeTimeProvider time,
        VariableDimensionEmbeddingProviderFactory? variableDim)
    {
        Root = root;
        AgentId = agentId;
        Service = service;
        Time = time;
        VariableDim = variableDim;
    }

    public string Root { get; }

    public string AgentId { get; }

    public SqliteMemoryService Service { get; }

    public FakeTimeProvider Time { get; }

    public VariableDimensionEmbeddingProviderFactory? VariableDim { get; }

    public static MemoryTestHarness Create(string agentId = "test-agent", IModelConcurrencyLimiter? limiter = null)
        => CreateInternal(agentId, variableDim: null, limiter);

    public static MemoryTestHarness CreateWithVariableDimension(int initialDimensions, string agentId = "test-agent")
        => CreateInternal(agentId, new VariableDimensionEmbeddingProviderFactory(initialDimensions), limiter: null);

    private static MemoryTestHarness CreateInternal(
        string agentId,
        VariableDimensionEmbeddingProviderFactory? variableDim,
        IModelConcurrencyLimiter? limiter)
    {
        var root = Path.Combine(Path.GetTempPath(), "llamashears-memory-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        var configs = Substitute.For<IAgentConfigProvider>();
        configs.GetConfigAsync(agentId, Arg.Any<CancellationToken>())
            .Returns(new ValueTask<AgentConfig?>(new AgentConfig(
                Model: new ModelConfiguration(new CompositeIdentity("STUB", "stub-chat")),
                Id: agentId,
                WorkspacePath: root,
                Embedding: new ModelConfiguration(new CompositeIdentity("STUB", "stub-embed")))));

        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddSeconds(1_700_000_000));
        var options = Options.Create(new MemoryServiceOptions());
        IEmbeddingProviderFactory[] factories = variableDim is null
            ? [new StubEmbeddingProviderFactory()]
            : [variableDim];
        if (limiter is null)
        {
            var noLimits = Substitute.For<IOptionsMonitor<ProviderConcurrencyOptions>>();
            noLimits.CurrentValue.Returns(new ProviderConcurrencyOptions());
            limiter = new ModelConcurrencyLimiter(noLimits, TimeProvider.System);
        }
        var service = new SqliteMemoryService(
            configs,
            factories,
            limiter,
            time,
            options,
            new PassthroughFileParserCache<SqliteMemoryService>(),
            NullLogger<SqliteMemoryService>.Instance);

        return new MemoryTestHarness(root, agentId, service, time, variableDim);
    }

    public string PathOf(params string[] parts) => Path.Combine([Root, .. parts]);

    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
