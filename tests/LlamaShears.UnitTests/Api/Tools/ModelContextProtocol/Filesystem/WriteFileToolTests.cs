using LlamaShears.Api.Tools.ModelContextProtocol.Filesystem;
using LlamaShears.Core.Paths;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;

namespace LlamaShears.UnitTests.Api.Tools.ModelContextProtocol.Filesystem;

public sealed partial class FileToolsTests
{
    [Test]
    public async Task WritesNewFileAndCreatesParentDirectories()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.WriteFile("notes/scratch.txt", "hello", overwrite: false, CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Written).IsTrue();
        await Assert.That(result.BytesWritten).IsEqualTo(5);
        await Assert.That(result.Overwritten).IsFalse();
        await Assert.That(File.Exists(temp.PathOf("notes", "scratch.txt"))).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("notes", "scratch.txt"))).IsEqualTo("hello");
    }

    [Test]
    public async Task RefusesWhenFileExistsAndOverwriteIsFalse()
    {
        using var temp = TempWorkspace.Create();
        await File.WriteAllTextAsync(temp.PathOf("a.txt"), "original");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.WriteFile("a.txt", "new", overwrite: false, CancellationToken.None);

        await Assert.That(result.Written).IsFalse();
        await Assert.That(result.Error).IsNotNull().And.Contains("already exists");
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("a.txt"))).IsEqualTo("original");
    }

    [Test]
    public async Task ReplacesExistingFileWhenOverwriteIsTrue()
    {
        using var temp = TempWorkspace.Create();
        await File.WriteAllTextAsync(temp.PathOf("a.txt"), "original");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.WriteFile("a.txt", "new", overwrite: true, CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Written).IsTrue();
        await Assert.That(result.Overwritten).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("a.txt"))).IsEqualTo("new");
    }

    [Test]
    public async Task RefusesWritesIntoSystemSubfolder()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.WriteFile("system/anything.md", "x", overwrite: true, CancellationToken.None);

        await Assert.That(result.Written).IsFalse();
        await Assert.That(result.Error).IsNotNull().And.Contains("'system/'");
        await Assert.That(File.Exists(temp.PathOf("system", "anything.md"))).IsFalse();
    }

    [Test]
    public async Task RefusesWritesOutsideWorkspace()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.WriteFile("../escape.txt", "x", overwrite: true, CancellationToken.None);

        await Assert.That(result.Written).IsFalse();
        await Assert.That(result.Error).IsNotNull().And.Contains("outside the agent workspace");
    }

    // Regression: file_write put a UTF-8 byte order mark in front of the content,
    // so the kernel no longer recognized a script's '#!' line and strict JSON
    // parsers rejected the file.
    [Test]
    public async Task RegressionWriteFileWritesOnlyTheRequestedBytes()
    {
        using var temp = TempWorkspace.Create();
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.WriteFile("run.sh", "#!/bin/sh\n", overwrite: false, CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(temp.PathOf("run.sh"), CancellationToken.None);
        await Assert.That(bytes).IsEquivalentTo("#!/bin/sh\n"u8.ToArray(), CollectionOrdering.Matching);
        await Assert.That(result.BytesWritten).IsEqualTo(bytes.Length);
    }
}
