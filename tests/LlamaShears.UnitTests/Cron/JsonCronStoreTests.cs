using System.Text.Json;
using LlamaShears.Core.Abstractions.Paths;
using LlamaShears.Core.Cron;
using LlamaShears.Core.Paths;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LlamaShears.UnitTests.Cron;

public sealed class JsonCronStoreTests
{
    [Test]
    public async Task GetAllOnFreshStoreReturnsEmpty()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var jobs = await store.GetAllAsync("agent-a");

        await Assert.That(jobs).IsEmpty();
    }

    [Test]
    public async Task UpsertPersistsAcrossInstances()
    {
        using var fixture = new TempRoot();
        var first = NewStore(fixture);

        var job = NewJob("agent-a", "nightly", "0 0 * * *", "wake up");
        await first.UpsertAsync(job);

        var second = NewStore(fixture);
        var roundTripped = await second.GetAsync("agent-a", job.Id);

        await Assert.That(roundTripped).IsNotNull();
        await Assert.That(roundTripped!.Name).IsEqualTo("nightly");
        await Assert.That(roundTripped.AgentId).IsEqualTo("agent-a");
        await Assert.That(roundTripped.CronExpression).IsEqualTo("0 0 * * *");
        await Assert.That(roundTripped.Prompt).IsEqualTo("wake up");
    }

    [Test]
    public async Task UpsertReplacesExistingByIdNotByContent()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "v1", "0 0 * * *", "first");
        await store.UpsertAsync(job);
        await store.UpsertAsync(job with { Name = "v2", Prompt = "second" });

        var all = await store.GetAllAsync("agent-a");
        await Assert.That(all).HasSingleItem();
        await Assert.That(all[0].Name).IsEqualTo("v2");
        await Assert.That(all[0].Prompt).IsEqualTo("second");
    }

    [Test]
    public async Task RemoveReturnsTrueOnceAndFalseAfterward()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "n", "0 0 * * *", "p");
        await store.UpsertAsync(job);

        await Assert.That(await store.RemoveAsync("agent-a", job.Id)).IsTrue();
        await Assert.That(await store.RemoveAsync("agent-a", job.Id)).IsFalse();
        await Assert.That(await store.GetAsync("agent-a", job.Id)).IsNull();
    }

    [Test]
    public async Task UpdateAppliesToTheStoredJobAndPersists()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "v1", "0 0 * * *", "first");
        await store.UpsertAsync(job);
        await store.UpsertAsync(job with { Prompt = "second" });

        var updated = await store.UpdateAsync("agent-a", job.Id, current => current with { Name = "v2" });

        await Assert.That(updated).IsNotNull();
        await Assert.That(updated!.Name).IsEqualTo("v2");
        await Assert.That(updated.Prompt).IsEqualTo("second");

        var reloaded = await NewStore(fixture).GetAsync("agent-a", job.Id);
        await Assert.That(reloaded!.Name).IsEqualTo("v2");
        await Assert.That(reloaded.Prompt).IsEqualTo("second");
    }

    [Test]
    public async Task UpdateDoesNotRecreateARemovedJob()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "n", "0 0 * * *", "p");
        await store.UpsertAsync(job);
        await store.RemoveAsync("agent-a", job.Id);

        var called = false;
        var updated = await store.UpdateAsync("agent-a", job.Id, current =>
        {
            called = true;
            return current;
        });

        await Assert.That(updated).IsNull();
        await Assert.That(called).IsFalse();
        await Assert.That(await store.GetAllAsync("agent-a")).IsEmpty();
    }

    [Test]
    public async Task UpdateReturnsNullForOtherAgentsJob()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "n", "0 0 * * *", "p");
        await store.UpsertAsync(job);

        await Assert.That(await store.UpdateAsync("agent-b", job.Id, current => current with { Name = "x" })).IsNull();
        await Assert.That((await store.GetAsync("agent-a", job.Id))!.Name).IsEqualTo("n");
        await Assert.That(await store.GetAllAsync("agent-b")).IsEmpty();
    }

    [Test]
    public async Task UpdateRejectsChangingIdOrAgent()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "n", "0 0 * * *", "p");
        await store.UpsertAsync(job);

        await Assert.That(async () => await store.UpdateAsync("agent-a", job.Id, current => current with { Id = Guid.NewGuid() }))
            .Throws<InvalidOperationException>();
        await Assert.That(async () => await store.UpdateAsync("agent-a", job.Id, current => current with { AgentId = "agent-b" }))
            .Throws<InvalidOperationException>();
        await Assert.That(await store.GetAsync("agent-a", job.Id)).IsEqualTo(job);
    }

    [Test]
    public async Task GetReturnsNullForOtherAgentsJob()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "n", "0 0 * * *", "p");
        await store.UpsertAsync(job);

        await Assert.That(await store.GetAsync("agent-b", job.Id)).IsNull();
    }

    [Test]
    public async Task RemoveReturnsFalseForOtherAgentsJob()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        var job = NewJob("agent-a", "n", "0 0 * * *", "p");
        await store.UpsertAsync(job);

        await Assert.That(await store.RemoveAsync("agent-b", job.Id)).IsFalse();
        await Assert.That(await store.GetAsync("agent-a", job.Id)).IsNotNull();
    }

    [Test]
    public async Task GetAllOnlySeesCallingAgentsJobs()
    {
        using var fixture = new TempRoot();
        var store = NewStore(fixture);

        await store.UpsertAsync(NewJob("agent-a", "a1", "0 0 * * *", "p"));
        await store.UpsertAsync(NewJob("agent-a", "a2", "0 1 * * *", "p"));
        await store.UpsertAsync(NewJob("agent-b", "b1", "0 2 * * *", "p"));

        var aJobs = await store.GetAllAsync("agent-a");
        var bJobs = await store.GetAllAsync("agent-b");

        await Assert.That(aJobs.Count).IsEqualTo(2);
        await Assert.That(bJobs.Count).IsEqualTo(1);
    }

    [Test]
    public async Task LoadHandlesGarbageJsonByStartingEmpty()
    {
        using var fixture = new TempRoot();
        var cronRoot = new ApplicationPathProvider(Options.Create(new ShearsPathsOptions { DataRoot = fixture.Path }))
            .GetPath(PathKind.Data, "cron", ensureExists: true);
        await File.WriteAllTextAsync(Path.Combine(cronRoot, "agent-a.json"), "{ this is not json");

        var store = NewStore(fixture);

        var jobs = await store.GetAllAsync("agent-a");
        await Assert.That(jobs).IsEmpty();
    }

    [Test]
    public async Task LoadDedupesDuplicateIdsLastWriteWins()
    {
        using var fixture = new TempRoot();
        var cronRoot = new ApplicationPathProvider(Options.Create(new ShearsPathsOptions { DataRoot = fixture.Path }))
            .GetPath(PathKind.Data, "cron", ensureExists: true);
        var sharedId = Guid.NewGuid();
        var earlier = NewJob("agent-a", "earlier", "0 0 * * *", "earlier-prompt") with { Id = sharedId };
        var later = NewJob("agent-a", "later", "0 1 * * *", "later-prompt") with { Id = sharedId };
        await File.WriteAllTextAsync(
            Path.Combine(cronRoot, "agent-a.json"),
            JsonSerializer.Serialize(new[] { earlier, later }));

        var store = NewStore(fixture);

        var jobs = await store.GetAllAsync("agent-a");
        await Assert.That(jobs).HasSingleItem();
        await Assert.That(jobs[0].Name).IsEqualTo("later");
        await Assert.That(jobs[0].Prompt).IsEqualTo("later-prompt");
    }

    [Test]
    public async Task LoadSkipsJobsWhoseAgentIdDoesNotMatchTheFile()
    {
        using var fixture = new TempRoot();
        var cronRoot = new ApplicationPathProvider(Options.Create(new ShearsPathsOptions { DataRoot = fixture.Path }))
            .GetPath(PathKind.Data, "cron", ensureExists: true);
        var ownJob = NewJob("agent-a", "own", "0 0 * * *", "p");
        var foreignJob = NewJob("agent-b", "foreign", "0 1 * * *", "p");
        await File.WriteAllTextAsync(
            Path.Combine(cronRoot, "agent-a.json"),
            JsonSerializer.Serialize(new[] { ownJob, foreignJob }));

        var store = NewStore(fixture);

        var jobs = await store.GetAllAsync("agent-a");
        await Assert.That(jobs).HasSingleItem();
        await Assert.That(jobs[0].Name).IsEqualTo("own");
    }

    private static ICronStore NewStore(TempRoot fixture)
    {
        IApplicationPathProvider paths = new ApplicationPathProvider(Options.Create(new ShearsPathsOptions { DataRoot = fixture.Path }));
        return new JsonCronStore(paths, NullLogger<JsonCronStore>.Instance);
    }

    private static CronJob NewJob(string agentId, string name, string expression, string prompt) =>
        new CronJob(Id: Guid.NewGuid(), AgentId: agentId, Name: name, CronExpression: expression, Prompt: prompt,
            CreatedAt: DateTimeOffset.UnixEpoch);

    private sealed class TempRoot : IDisposable
    {
        public TempRoot()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"llamashears-cron-{Guid.NewGuid():N}");
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
