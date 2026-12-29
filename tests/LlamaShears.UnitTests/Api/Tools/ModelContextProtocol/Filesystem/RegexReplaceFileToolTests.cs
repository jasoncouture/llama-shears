using System.Text;
using LlamaShears.Api.Tools.ModelContextProtocol.Filesystem;
using LlamaShears.Core.Paths;
using Microsoft.Extensions.Logging.Abstractions;
using TUnit.Assertions.Enums;

namespace LlamaShears.UnitTests.Api.Tools.ModelContextProtocol.Filesystem;

public sealed partial class FileToolsTests
{
    [Test]
    public async Task ReplacesMatchesAndReportsCount()
    {
        using var temp = TempWorkspace.Create();
        await File.WriteAllTextAsync(temp.PathOf("a.txt"), "foo bar foo");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.RegexReplaceFile(
            "a.txt",
            "foo",
            "baz",
            caseInsensitive: false,
            multiline: true,
            maxReplacements: 0,
            CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Edited).IsTrue();
        await Assert.That(result.Replacements).IsEqualTo(2);
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("a.txt"))).IsEqualTo("baz bar baz");
    }

    [Test]
    public async Task RespectsMaxReplacementsCap()
    {
        using var temp = TempWorkspace.Create();
        await File.WriteAllTextAsync(temp.PathOf("a.txt"), "foo foo foo");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.RegexReplaceFile(
            "a.txt",
            "foo",
            "X",
            caseInsensitive: false,
            multiline: true,
            maxReplacements: 1,
            CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Edited).IsTrue();
        await Assert.That(result.Replacements).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("a.txt"))).IsEqualTo("X foo foo");
    }

    [Test]
    public async Task ReportsZeroReplacementsWhenPatternDoesNotMatch()
    {
        using var temp = TempWorkspace.Create();
        await File.WriteAllTextAsync(temp.PathOf("a.txt"), "hello");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.RegexReplaceFile(
            "a.txt",
            "world",
            "WORLD",
            caseInsensitive: false,
            multiline: true,
            maxReplacements: 0,
            CancellationToken.None);

        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Edited).IsFalse();
        await Assert.That(result.Replacements).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("a.txt"))).IsEqualTo("hello");
    }

    [Test]
    public async Task RefusesEditingFilesInsideSystemSubfolder()
    {
        using var temp = TempWorkspace.Create();
        Directory.CreateDirectory(temp.PathOf("system"));
        await File.WriteAllTextAsync(temp.PathOf("system", "x.md"), "foo");
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.RegexReplaceFile(
            "system/x.md",
            "foo",
            "bar",
            caseInsensitive: false,
            multiline: true,
            maxReplacements: 0,
            CancellationToken.None);

        await Assert.That(result.Edited).IsFalse();
        await Assert.That(result.Error).IsNotNull().And.Contains("'system/'");
        await Assert.That(await File.ReadAllTextAsync(temp.PathOf("system", "x.md"))).IsEqualTo("foo");
    }

    // Regression: file_regex_replace rewrote every file as UTF-8 with a byte order
    // mark, adding one to files that had none and converting UTF-16 files.
    [Test]
    [Arguments("utf-8", false)]
    [Arguments("utf-8", true)]
    [Arguments("utf-16", true)]
    public async Task RegressionRegexReplaceKeepsTheFileEncoding(string encodingName, bool byteOrderMark)
    {
        using var temp = TempWorkspace.Create();
        var encoding = Encoding.GetEncoding(encodingName);
        byte[] preamble = byteOrderMark ? encoding.GetPreamble() : [];
        await File.WriteAllBytesAsync(temp.PathOf("a.txt"), [.. preamble, .. encoding.GetBytes("foo é")], CancellationToken.None);
        var tool = new FileTools(new StubAgentWorkspaceLocator(temp.Workspace), new PathExpander(), TestFileProtectionPolicies.AllowAll, NullLogger<FileTools>.Instance);

        var result = await tool.RegexReplaceFile(
            "a.txt",
            "foo",
            "bar",
            caseInsensitive: false,
            multiline: true,
            maxReplacements: 0,
            CancellationToken.None);

        await Assert.That(result.Edited).IsTrue();
        byte[] expected = [.. preamble, .. encoding.GetBytes("bar é")];
        var bytes = await File.ReadAllBytesAsync(temp.PathOf("a.txt"), CancellationToken.None);
        await Assert.That(bytes).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }
}
