using Ardalis.Result;
using soft.square.net.WebApi.Contracts.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;

/// <summary>A folder rule on a real (SQLite) queue: a first upload and a new version each leave one pending deposit row; a file elsewhere leaves none.</summary>
public sealed class FolderRuleEventStoreTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private readonly ArchivingDatabase _db = new();
    private readonly Guid _folder = Guid.NewGuid();
    private readonly IOwnStorage _storage = Substitute.For<IOwnStorage>();

    public void Dispose() => _db.Dispose();

    private Guid File(int version, bool inFolder = true)
    {
        var id = Guid.NewGuid();
        _storage.ItemAsync(id, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new OwnFile(id, "f.jpg", "image/jpeg", 100, version, null, false, true, false, inFolder ? [_folder] : [Guid.NewGuid()])));
        return id;
    }

    private static StorageFileData Data(string change, Guid id, int version) => new(change, id, "File", "f.jpg", null, version, "ana", Now, null);

    /// <summary>Handles the events in one tenant, as the event handler does: one scope, a save after.</summary>
    private async Task HandleAsync(params StorageFileData[] events)
    {
        await using var context = _db.For("acme");
        var store = new ConnectorStore(context);
        store.Add(DepositRule.Create(DepositRules.Folder, true, _folder, "Photos", null, null, null, "u", Now));
        await store.SaveAsync(Ct);
        var central = Substitute.For<ICentralClient>();
        var options = Options.Create(new ArchivingOptions { CentralTenant = "central" }); // no service client: deposits wait as pending
        var guard = new ConnectorGuard(options, central, TimeProvider.System);
        var caller = new ConnectorCaller(Substitute.For<ITenantContext>(), Substitute.For<IAccessScopes>(), Substitute.For<IHttpContextAccessor>());
        var deposits = new DepositService(store, _storage, Substitute.For<IMediaReader>(), central, guard, caller);
        var rules = new RuleDeposits(store, _storage, Substitute.For<IMediaReader>(), deposits, guard, options, NullLogger<RuleDeposits>.Instance);
        foreach (var e in events) await rules.OnFileAddedAsync(e, Ct);
        await store.SaveAsync(Ct);
    }

    private async Task<SentDeposit?> DepositAsync(Guid file, int version)
    {
        await using var context = _db.For("acme");
        return await new ConnectorStore(context).SentAsync(file.ToString("D"), version, Ct);
    }

    [Fact]
    public async Task A_first_upload_leaves_a_pending_deposit_of_version_1()
    {
        var file = File(1);

        await HandleAsync(Data("created", file, 1));

        var deposit = (await DepositAsync(file, 1)).ShouldNotBeNull();
        (deposit.Rule, deposit.State).ShouldBe((DepositRules.Folder, SentState.Pending));
    }

    [Fact]
    public async Task A_first_upload_then_a_new_version_leave_one_row_each()
    {
        var file = File(2);

        await HandleAsync(Data("created", file, 1), Data("versioned", file, 2));

        (await DepositAsync(file, 1)).ShouldNotBeNull();
        (await DepositAsync(file, 2)).ShouldNotBeNull();
    }

    [Fact]
    public async Task A_file_outside_the_folder_leaves_nothing()
    {
        var file = File(1, inFolder: false);

        await HandleAsync(Data("created", file, 1));

        (await DepositAsync(file, 1)).ShouldBeNull();
    }
}
