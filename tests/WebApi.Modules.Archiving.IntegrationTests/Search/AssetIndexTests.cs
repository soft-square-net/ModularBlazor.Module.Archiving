using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;
using soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Search;

/// <summary>
/// The archive's search index on a real OpenSearch (<c>ARCHIVING_TEST_OPENSEARCH</c>, e.g. <c>http://localhost:19200</c>; the tests skip without it) over
/// the real store (SQLite): above all <b>security trimming</b>. For every viewer, what the index alone returns (before the database re-check)
/// equals what <see cref="AssetAccess.CanSee"/> allows, after every kind of change; and an index that is wrong or stale still cannot show a file.
/// </summary>
public sealed class AssetIndexTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly string[] Viewers = ["acme", "globex", "initech", "stranger", "ACME"];

    private readonly ArchivingDatabase _db = new();
    private readonly HttpClient _http = new();
    private readonly string _prefix = $"t{Guid.NewGuid():N}"[..13];
    private readonly string? _url = Environment.GetEnvironmentVariable("ARCHIVING_TEST_OPENSEARCH")?.TrimEnd('/');

    public void Dispose()
    {
        if (!string.IsNullOrWhiteSpace(_url))
            try { _http.DeleteAsync($"{_url}/{_prefix}-*").GetAwaiter().GetResult(); } catch (HttpRequestException) { }
        _http.Dispose();
        _db.Dispose();
    }

    private string Url
    {
        get
        {
            Assert.SkipWhen(string.IsNullOrWhiteSpace(_url), "Set ARCHIVING_TEST_OPENSEARCH to a disposable OpenSearch.");
            return _url!;
        }
    }

    private static ITenantContext Tenant(string id, string? caller = null)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.Tenant.Returns(new TenantInfo(id, id, TenantStatus.Active, [], "", ""));
        tenant.TenantId.Returns(id);   // a default interface member: a substitute does not compute it
        if (caller is not null)
        {
            tenant.IsCrossTenant.Returns(true);
            tenant.CallerTenantId.Returns(caller);
        }
        return tenant;
    }

    private OpenSearchAssetIndex Index(string? url = null) =>
        new(_http, Tenant("central"), Options.Create(new ArchivingOptions { OpenSearchUrl = url ?? Url, SearchIndexPrefix = _prefix, SearchReindexBatch = 3 }));

    /// <summary>One request's worth of services over a new context, with the index kept in step on every save.</summary>
    private sealed record Scope(ArchivingDbContext Context, CentralStore Store, OpenSearchAssetIndex Index, AssetReader Reader) : IAsyncDisposable
    {
        public AssetSearcher Searcher => new(Store, Index, Reader, NullLogger<AssetSearcher>.Instance);
        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private Scope Open(string? url = null)
    {
        var context = _db.For("central");
        var index = Index(url);
        var reader = new AssetReader(context);
        return new Scope(context, new CentralStore(context, new AssetIndexSync(context, index, reader, NullLogger<AssetIndexSync>.Instance)), index, reader);
    }

    private static ArchiveAsset.Manifest Manifest(string file, string title = "title", string[]? keywords = null, string? description = null) =>
        new(file, "image/jpeg", 10, Hash, "Own", null, [new("ar", title, description)], keywords ?? [], [], [], "ar", null, null, "publish");

    private async Task<Dictionary<string, Guid>> SeedAsync()
    {
        await using var scope = Open();
        var ids = new Dictionary<string, Guid>();
        var collections = new Dictionary<string, Collection>();
        async Task Add(string name, string owner, ArchiveVisibility visibility, string[]? allowed, AssetState state)
        {
            if (!collections.TryGetValue(owner, out var collection))
            {
                collection = Collection.Open(owner, owner, ArchiveVisibility.Organization, null, Now);
                scope.Store.Add(collection);
                collections[owner] = collection;
            }
            var asset = ArchiveAsset.Deposit(collection, name, 1, Manifest($"report-{name}.jpg"), visibility, allowed, true, "u", Now);
            if (state is AssetState.Stored or AssetState.Withdrawn) asset.Stored(Guid.NewGuid(), Now);
            if (state == AssetState.Withdrawn) asset.Withdraw("takedown", Now);
            if (state == AssetState.Failed) asset.Failed("x", Now);
            scope.Store.Add(asset);
            ids[name] = asset.Id;
        }
        await Add("a-org", "acme", ArchiveVisibility.Organization, null, AssetState.Stored);
        await Add("a-pub", "acme", ArchiveVisibility.Publications, ["globex"], AssetState.Stored);
        await Add("a-own", "acme", ArchiveVisibility.Owner, null, AssetState.Stored);
        await Add("a-wd", "acme", ArchiveVisibility.Organization, null, AssetState.Withdrawn);
        await Add("a-imp", "acme", ArchiveVisibility.Organization, null, AssetState.Importing);
        await Add("g-org", "globex", ArchiveVisibility.Organization, null, AssetState.Stored);
        await Add("g-pub", "globex", ArchiveVisibility.Publications, ["initech", "acme"], AssetState.Stored);
        await Add("i-fail", "initech", ArchiveVisibility.Organization, null, AssetState.Failed);
        await scope.Store.SaveAsync(Ct);
        return ids;
    }

    /// <summary>What the index alone answers for a viewer (before the use case reads the database again).</summary>
    private static async Task<List<Guid>> RawAsync(Scope scope, string? viewer, string? text = null)
    {
        var hits = await scope.Index.SearchAsync(AssetSearchQuery.Build(new AssetFilter(text, null, null, null, null, null, viewer, 0, 100)), Ct);
        return [.. hits!.Ids.Order()];
    }

    private static async Task<List<Guid>> OracleAsync(Scope scope, string? viewer) =>
        [.. (await scope.Context.Assets.AsNoTracking().ToListAsync(Ct)).Where(a => viewer is null || AssetAccess.CanSee(a, viewer, hasReadLink: true)).Select(a => a.Id).Order()];

    [Fact]
    public async Task For_every_viewer_the_index_returns_exactly_what_the_visibility_rule_allows()
    {
        _ = Url;
        var ids = await SeedAsync();
        await using var scope = Open();

        foreach (var viewer in Viewers.Append(null))
        {
            var expected = await OracleAsync(scope, viewer);
            (await RawAsync(scope, viewer)).ShouldBe(expected, $"no text, viewer {viewer}");
            (await RawAsync(scope, viewer, "report")).ShouldBe(expected, $"text, viewer {viewer}");
        }
        // Spot checks, so the oracle itself is not the only witness.
        var stranger = await RawAsync(scope, "stranger");
        stranger.ShouldBe([ids["a-org"], ids["g-org"]], ignoreOrder: true);
        (await RawAsync(scope, "globex")).ShouldBe([ids["a-org"], ids["a-pub"], ids["g-org"], ids["g-pub"]], ignoreOrder: true);
        (await RawAsync(scope, "initech")).ShouldBe([ids["a-org"], ids["g-org"], ids["g-pub"], ids["i-fail"]], ignoreOrder: true);
        (await RawAsync(scope, null)).Count.ShouldBe(ids.Count);
    }

    [Fact]
    public async Task A_change_reaches_the_index_through_the_save_and_nobody_else_sees_a_narrowed_or_withdrawn_file()
    {
        _ = Url;
        var ids = await SeedAsync();
        await using (var scope = Open())
        {
            var narrowed = (await scope.Store.AssetAsync(ids["a-org"], Ct))!;
            narrowed.Narrow(ArchiveVisibility.Publications, ["globex"], Now);
            var withdrawn = (await scope.Store.AssetAsync(ids["g-org"], Ct))!;
            withdrawn.Withdraw("takedown", Now);
            await scope.Store.SaveAsync(Ct);
        }

        await using var check = Open();
        (await RawAsync(check, "stranger")).ShouldBeEmpty();
        (await RawAsync(check, "globex")).ShouldContain(ids["a-org"]);       // named
        (await RawAsync(check, "globex")).ShouldContain(ids["g-org"]);       // its own, withdrawn: the owner still sees it
        (await RawAsync(check, "initech")).ShouldNotContain(ids["g-org"]);   // withdrawn: never for others
        (await RawAsync(check, "initech")).ShouldNotContain(ids["a-org"]);
        foreach (var viewer in Viewers.Append(null))
            (await RawAsync(check, viewer)).ShouldBe(await OracleAsync(check, viewer), $"viewer {viewer}");
    }

    [Fact]
    public async Task An_index_that_is_stale_or_wrong_cannot_show_a_file_the_database_hides()
    {
        _ = Url;
        var ids = await SeedAsync();
        await using var scope = Open();
        // The database says owner-only; the index is made to say organization-wide (a missed update, a restored snapshot, a tampered document).
        var secret = (await scope.Store.AssetAsync(ids["a-own"], Ct))!;
        var lie = AssetDocument.From(secret, new Dictionary<string, IReadOnlyList<string>>()) with { Visibility = "organization" };
        await scope.Index.UpsertAsync([lie], Ct);

        (await RawAsync(scope, "stranger")).ShouldContain(secret.Id);        // the index alone now leaks it ...
        var (assets, _) = await scope.Searcher.SearchAsync(new AssetFilter("report", null, null, null, null, null, "stranger", 0, 100), Ct);
        assets.Select(a => a.Id).ShouldNotContain(secret.Id);                // ... and the search does not
        assets.Select(a => a.Id).ShouldBe([ids["a-org"], ids["g-org"]], ignoreOrder: true);

        // A document for a file the database does not have is dropped too.
        await scope.Index.UpsertAsync([lie with { Id = Guid.NewGuid() }], Ct);
        (await scope.Searcher.SearchAsync(new AssetFilter("report", null, null, null, null, null, "stranger", 0, 100), Ct)).Assets.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_catalogue_handler_trims_per_agreement_and_a_publication_without_one_sees_nothing()
    {
        _ = Url;
        var ids = await SeedAsync();

        async Task<Result<AssetPage>> AsAsync(string caller, params string[] readers)
        {
            await using var scope = Open();
            var tenant = Tenant("central", caller);
            var source = Substitute.For<IAgreementSource>();
            source.ListAsync(Arg.Any<CancellationToken>()).Returns(readers.Select(r => new Agreement(Guid.NewGuid(), r, "central", "Active",
                [Agreement.ArchiveRead], null, null, Now, Now, null)).ToList());
            var arcCaller = new ArchiveCaller(tenant, Substitute.For<IAccessScopes>(), Substitute.For<IHttpContextAccessor>());
            var options = Options.Create(new ArchivingOptions { Mode = ArchivingModes.Central });
            var clock = TimeProvider.System;
            var handler = new SearchCatalogHandler(scope.Store, new CentralGuard(options, clock), arcCaller, new AgreementResolver(source, arcCaller),
                new ActivityLog(scope.Store, arcCaller, clock), options, scope.Searcher,
                new AccessGrants(Substitute.For<IRequestStore>(), clock));
            return await handler.Handle(new SearchCatalogQuery("report", null, null, null, null, null), Ct);
        }

        var globex = await AsAsync("globex", "globex", "acme");
        globex.IsSuccess.ShouldBeTrue();
        globex.Value.Assets.Select(a => a.Id).ShouldBe([ids["a-org"], ids["a-pub"], ids["g-org"], ids["g-pub"]], ignoreOrder: true);
        globex.Value.Total.ShouldBe(4);
        // Its own files are its to download, whatever "originals open" says for the others.
        globex.Value.Assets.Where(a => a.SourceTenantId == "globex").ShouldAllBe(a => a.CanDownload);

        var noLink = await AsAsync("globex", "acme");            // globex has no agreement: not even its own files
        noLink.IsSuccess.ShouldBeFalse();
        noLink.Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task Arabic_and_English_words_are_found_by_their_stems_and_keyword_names_count()
    {
        _ = Url;
        await using (var scope = Open())
        {
            var collection = Collection.Open("acme", "acme", ArchiveVisibility.Organization, null, Now);
            scope.Store.Add(collection);
            var keyword = TermMapping.Create(new(MappingKinds.Keyword, "كرة القدم", "ar"), "acme", Now);
            scope.Store.Add(keyword);
            ArchiveAsset Make(string file, string title, string? description, string[]? keys = null) =>
                ArchiveAsset.Deposit(collection, file, 1, Manifest(file, title, keys, description), ArchiveVisibility.Organization, null, true, "u", Now);
            var school = Make("p1.jpg", "طلاب مدرسة الصحافة", null);
            var football = Make("p2.jpg", "مباراة", "ملعب كبير", [keyword.ArchiveKey]);
            var english = Make("p3.jpg", "title", "Photographs of the crowd");
            foreach (var asset in new[] { school, football, english }) { asset.Stored(Guid.NewGuid(), Now); scope.Store.Add(asset); }
            await scope.Store.SaveAsync(Ct);
            Ids = (school.Id, football.Id, english.Id);
        }

        await using var check = Open();
        async Task<List<Guid>> Find(string text) => [.. (await check.Searcher.SearchAsync(new AssetFilter(Core.RecordAggregate.SearchText.Normalize(text), null, null, null, null, null, "acme", 0, 20), Ct)).Assets.Select(a => a.Id)];
        (await Find("المدرسه")).ShouldBe([Ids.School]);                // alef-lam, ta marbuta folded to ha
        (await Find("مدرسة")).ShouldBe([Ids.School]);
        (await Find("القدم")).ShouldBe([Ids.Football]);                // by the keyword's name
        (await Find("photograph crowd")).ShouldBe([Ids.English]);        // english plural stems, every word must match
        (await Find("p2")).ShouldBe([Ids.Football]);                   // by file name
        (await Find("nothing like this")).ShouldBeEmpty();
    }

    private (Guid School, Guid Football, Guid English) Ids;

    [Fact]
    public async Task A_rebuild_restores_a_lost_index_in_steps()
    {
        _ = Url;
        var ids = await SeedAsync();
        await using var scope = Open();
        await scope.Index.ResetAsync(Ct);
        (await RawAsync(scope, null)).ShouldBeEmpty();

        var context = scope.Context;
        var tenant = Tenant("central");
        var scopes = Substitute.For<IAccessScopes>();
        scopes.HasPermissionAsync(ArchivingPermissions.CentralManage, Arg.Any<CancellationToken>()).Returns(true);
        var caller = new ArchiveCaller(tenant, scopes, Substitute.For<IHttpContextAccessor>());
        var options = Options.Create(new ArchivingOptions { Mode = ArchivingModes.Central, SearchReindexBatch = 3 });
        var handler = new ReindexAssetsHandler(scope.Store, new CentralGuard(options, TimeProvider.System), caller, scope.Index, scope.Reader,
            new AssetIndexer(scope.Index, scope.Reader), new ActivityLog(scope.Store, caller, TimeProvider.System), options);

        int? cursor = null;
        var steps = 0;
        var written = 0;
        do
        {
            var step = await handler.Handle(new ReindexAssetsCommand(cursor), Ct);
            step.IsSuccess.ShouldBeTrue();
            written += step.Value.Indexed;
            cursor = step.Value.Next;
            steps++;
        } while (cursor is not null && steps < 10);

        steps.ShouldBe(3);                                   // 8 files in batches of 3
        written.ShouldBe(ids.Count);
        foreach (var viewer in Viewers.Append(null))
            (await RawAsync(scope, viewer)).ShouldBe(await OracleAsync(scope, viewer), $"viewer {viewer}");
        context.ShouldNotBeNull();
    }

    [Fact]
    public async Task When_the_cluster_does_not_answer_the_catalogue_is_searched_in_SQL_and_still_trimmed()
    {
        _ = Url;
        var ids = await SeedAsync();
        await using var scope = Open("http://127.0.0.1:1");   // nothing listens there

        var (assets, _) = await scope.Searcher.SearchAsync(new AssetFilter("report", null, null, null, null, null, "stranger", 0, 100), Ct);

        assets.Select(a => a.Id).ShouldBe([ids["a-org"], ids["g-org"]], ignoreOrder: true);
    }

    [Fact]
    public async Task A_save_while_the_cluster_is_down_still_succeeds()
    {
        _ = Url;
        await using var scope = Open("http://127.0.0.1:1");
        var collection = Collection.Open("acme", "acme", ArchiveVisibility.Organization, null, Now);
        scope.Store.Add(collection);
        scope.Store.Add(ArchiveAsset.Deposit(collection, "f", 1, Manifest("x.jpg"), ArchiveVisibility.Organization, null, true, "u", Now));

        await scope.Store.SaveAsync(Ct);

        (await scope.Context.Assets.CountAsync(Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task The_index_mapping_is_strict_and_the_alias_belongs_to_the_tenant()
    {
        var url = Url;
        await using var scope = Open();
        await scope.Index.EnsureAsync(Ct);
        var alias = AssetIndexDefinition.Alias(_prefix, "central");

        using var mapping = JsonDocument.Parse(await _http.GetStringAsync($"{url}/{alias}/_mapping", Ct));
        mapping.RootElement.GetProperty(AssetIndexDefinition.Index(alias)).GetProperty("mappings").GetProperty("dynamic").GetString().ShouldBe("strict");
        AssetIndexDefinition.Alias("p", "Central").ShouldNotBe(AssetIndexDefinition.Alias("p", "central"));   // an id an index name cannot hold gets a hash
        AssetIndexDefinition.Alias("p", "a").ShouldNotBe(AssetIndexDefinition.Alias("p", "b"));
    }
}
