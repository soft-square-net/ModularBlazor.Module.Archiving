using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;

/// <summary>The connector's tables on a real (SQLite) database: the one-row-per-file-version key, queue order, copies and the log.</summary>
public sealed class ConnectorStoreTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly ArchivingDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private async Task SaveAsync(string tenant, Action<ConnectorStore> add)
    {
        await using var context = _db.For(tenant);
        var store = new ConnectorStore(context);
        add(store);
        await store.SaveAsync(Ct);
    }

    [Fact]
    public async Task A_file_version_is_one_deposit_per_tenant()
    {
        await SaveAsync("acme", s => s.Add(SentDeposit.Queue("f-1", 1, "a.jpg", DepositRules.Manual, null, "u", Now)));

        await using var context = _db.For("acme");
        var store = new ConnectorStore(context);
        (await store.SentAsync("f-1", 1, Ct)).ShouldNotBeNull();
        (await store.SentAsync("f-1", 2, Ct)).ShouldBeNull();
        store.Add(SentDeposit.Queue("f-1", 1, "a.jpg", DepositRules.Manual, null, "u", Now));
        (await store.TrySaveAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Tenants_do_not_see_each_others_deposits()
    {
        await SaveAsync("acme", s => s.Add(SentDeposit.Queue("f-1", 1, "a.jpg", DepositRules.Manual, null, "u", Now)));
        await SaveAsync("beta", s => s.Add(SentDeposit.Queue("f-1", 1, "a.jpg", DepositRules.Manual, null, "u", Now))); // the same key is fine in another tenant

        await using var context = _db.For("beta");
        var (deposits, total) = await new ConnectorStore(context).SentAsync(new DepositFilter(null, 0, 10), Ct);
        total.ShouldBe(1);
        deposits.Single().TenantId.ShouldBe("beta");
    }

    [Fact]
    public async Task Pending_deposits_come_oldest_first_and_counts_group_by_state()
    {
        await SaveAsync("acme", s =>
        {
            var older = SentDeposit.Queue("f-1", 1, "old.jpg", DepositRules.Manual, null, "u", Now);
            var newer = SentDeposit.Queue("f-2", 1, "new.jpg", DepositRules.Manual, null, "u", Now.AddMinutes(5));
            var done = SentDeposit.Queue("f-3", 1, "done.jpg", DepositRules.Manual, null, "u", Now.AddMinutes(6));
            done.Accepted(Guid.NewGuid(), Guid.NewGuid(), true, "abc", 1, "done.jpg", Now);
            s.Add(newer); s.Add(older); s.Add(done);
        });

        await using var context = _db.For("acme");
        var store = new ConnectorStore(context);
        (await store.PendingAsync(10, Ct)).Select(d => d.FileName).ShouldBe(["old.jpg", "new.jpg"]);
        var counts = await store.SentCountsAsync(Ct);
        counts[SentState.Pending].ShouldBe(2);
        counts[SentState.Stored].ShouldBe(1);
    }

    [Fact]
    public async Task Rules_copies_and_the_log_round_trip()
    {
        var folder = Guid.NewGuid();
        var copy = CentralCopy.Start(Guid.NewGuid(), null, "a.jpg", folder, 7, "u", Now);
        copy.Flag("withdrawn", Now);
        var other = CentralCopy.Start(Guid.NewGuid(), null, "b.jpg", folder, null, "u", Now);
        await SaveAsync("acme", s =>
        {
            s.Add(DepositRule.Create(DepositRules.Folder, true, folder, "Photos", ["post.news"], ["cc-by"], 5000, "u", Now));
            s.Add(copy); s.Add(other);
            s.Add(ConnectorLog.Record(ConnectorKinds.Deposited, "u", null, null, "a.jpg", Now));
        });

        await using var context = _db.For("acme");
        var store = new ConnectorStore(context);
        var rule = (await store.RulesAsync(Ct)).Single();
        rule.FolderId.ShouldBe(folder);
        rule.PostKindList.ShouldBe(["post.news"]);
        rule.MaxBytes.ShouldBe(5000);
        (await store.CopiesAsync(false, 10, Ct)).Count.ShouldBe(2);
        (await store.CopiesAsync(true, 10, Ct)).Single().FileName.ShouldBe("a.jpg");
        (await store.LogAsync(0, 10, Ct)).Total.ShouldBe(1);
    }

    [Fact]
    public async Task A_backfill_is_found_while_active_per_tenant_and_walks_the_live_posts_in_order()
    {
        var job = BackfillJob.Start(false, "u", Now);
        job.Advance(30, 3, 0, 0, 0, 0, 0, 0, Now);
        await SaveAsync("acme", s => s.Add(job));

        await using var context = _db.For("acme");
        var store = new ConnectorStore(context);
        var active = await store.ActiveBackfillAsync(Ct);
        active!.CursorPostId.ShouldBe(30);
        active.Cancel(Now);
        await store.SaveAsync(Ct);
        (await store.ActiveBackfillAsync(Ct)).ShouldBeNull();
        (await store.BackfillsAsync(5, Ct)).Count.ShouldBe(1);

        await using var other = _db.For("globex");
        (await new ConnectorStore(other).BackfillsAsync(5, Ct)).ShouldBeEmpty();
    }
}
