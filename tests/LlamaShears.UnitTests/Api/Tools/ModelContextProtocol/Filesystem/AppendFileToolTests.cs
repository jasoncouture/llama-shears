using LlamaShears.Api.Tools.ModelContextProtocol.Filesystem;
using LlamaShears.Core.Paths;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;

namespace LlamaShears.UnitTests.Api.Tools.ModelContextProtocol.Filesystem;

public sealed partial class FileToolsTests
{
    [Test]
    public async Task AppendsToExistingFile()
    {
        using var temp = TempWorkspace.Create();
        await File.WriteAllTextAsync(temp.PathOf("log.txt"), "first\n");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.AppendFile("log.txt", "second\n", CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Appended).IsTrue();
        await Assert.That(result.BytesAppended).IsEqualTo(7);
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("log.txt"))).IsEqualTo("first\nsecond\n");
    }

    [Test]
    public async Task CreatesFileWhenMissing()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.AppendFile("nested/log.txt", "hello", CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Appended).IsTrue();
        await Assert.That(result.BytesAppended).IsEqualTo(5);
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("nested", "log.txt"))).IsEqualTo("hello");
    }

    [Test]
    public async Task RefusesAppendIntoSystemSubfolder()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.AppendFile("system/notes.md", "hi", CancellationToken.None);

        await Assert.That(result.Appended).IsFalse();
        await Assert.That(result.Error).IsNotNull().And.Contains("'system/'");
    }

    // Regression: file_append put a UTF-8 byte order mark at the start of any
    // file it created.
    [Test]
    public async Task RegressionAppendFileCreatesFileWithOnlyTheRequestedBytes()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.AppendFile("run.sh", "#!/bin/sh\n", CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(temp.PathOf("run.sh"), CancellationToken.None);
        await Assert.That(bytes).IsEquivalentTo("#!/bin/sh\n"u8.ToArray(), CollectionOrdering.Matching);
        await Assert.That(result.BytesAppended).IsEqualTo(bytes.Length);
    }
}
