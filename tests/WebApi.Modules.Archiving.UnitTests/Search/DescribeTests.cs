using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Search;

/// <summary>AI curation: a suggestion is only a suggestion; accepting fills gaps and never overwrites a curator.</summary>
public sealed class DescribeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ICentralStore _store = Substitute.For<ICentralStore>();
    private readonly IAssetDescriber _describer = Substitute.For<IAssetDescriber>();
    private readonly IAccessScopes _scopes = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();

    private CentralGuard Guard => new(Options.Create(new ArchivingOptions { Mode = ArchivingModes.Central }), _clock);

    private ArchiveCaller Caller(bool curator = true)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.Tenant.Returns(new TenantInfo("central", "central", TenantStatus.Active, [], "", ""));
        tenant.TenantId.Returns("central");
        _scopes.HasPermissionAsync(ArchivingPermissions.CentralCurate, Arg.Any<CancellationToken>()).Returns(curator);
        _scopes.HasPermissionAsync(ArchivingPermissions.CentralManage, Arg.Any<CancellationToken>()).Returns(false);
        return new ArchiveCaller(tenant, _scopes, Substitute.For<IHttpContextAccessor>());
    }

    private ArchiveAsset Asset(bool stored = true, ArchiveAsset.Text[]? texts = null, string[]? keywords = null)
    {
        var collection = Collection.Open("acme", "Acme", ArchiveVisibility.Organization, null, Now);
        var asset = ArchiveAsset.Deposit(collection, "f", 1,
            new("a.jpg", "image/jpeg", 1, Hash, "Own", "Credit", texts ?? [new("ar", "عنوان", null)], keywords ?? [], [], [], "ar", null, null, "publish"),
            ArchiveVisibility.Organization, null, true, "u", Now);
        if (stored) asset.Stored(Guid.NewGuid(), Now);
        _store.AssetAsync(asset.Id, Arg.Any<CancellationToken>()).Returns(asset);
        return asset;
    }

    [Fact]
    public async Task Describe_sends_the_stored_file_and_what_it_has_so_only_gaps_are_proposed()
    {
        var asset = Asset(texts: [new("ar", "عنوان", null)]);
        IReadOnlyList<DescribeSource>? sent = null;
        _describer.StartAsync(asset.StorageItemId!.Value, "ar", Arg.Do<IReadOnlyList<DescribeSource>>(s => sent = s), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new DescribeStarted("job1", "local", null)));

        var result = await new StartDescribeHandler(_store, Guard, Caller(), _describer).Handle(new StartDescribeCommand(asset.Id, null), Ct);

        result.IsSuccess.ShouldBeTrue();
        sent!.Single(s => s.Language == "ar").Title.ShouldBe("عنوان");
        sent.Single(s => s.Language == "ar").Description.ShouldBeNull();
    }

    [Fact]
    public async Task Describe_needs_a_curator_and_a_stored_file()
    {
        var importing = Asset(stored: false);
        (await new StartDescribeHandler(_store, Guard, Caller(), _describer).Handle(new StartDescribeCommand(importing.Id, null), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        var stored = Asset();
        (await new StartDescribeHandler(_store, Guard, Caller(curator: false), _describer).Handle(new StartDescribeCommand(stored.Id, null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        await _describer.DidNotReceiveWithAnyArgs().StartAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task A_suggestion_offers_only_empty_fields_and_maps_keywords_without_changing_anything()
    {
        var asset = Asset(texts: [new("ar", "عنوان", null)]);
        var known = TermMapping.Create(new(MappingKinds.Keyword, "كرة القدم", "ar"), "acme", Now);
        _store.FindMappingAsync(MappingKinds.Keyword, Arg.Any<IReadOnlyList<string>>(), TermMapping.NameKeyOf("كرة القدم"), "ar", Arg.Any<CancellationToken>()).Returns(known);
        _describer.OutcomeAsync("job1", Arg.Any<CancellationToken>()).Returns(Result.Success(new AiOutcome(AiOutcome.Done, null, "local",
            [new("caption", "ar", "عنوان آخر", "draft"), new("description", "ar", "وصف", "draft"), new("caption", "en", "Title", "translation"), new("altText", "en", "Alt", "draft")],
            [new("كرة القدم", "ar"), new("Stadium", "en")])));

        var result = await new GetDescribeHandler(_store, Guard, Caller(), _describer).Handle(new GetDescribeQuery(asset.Id, "job1"), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Texts.Select(t => (t.Language, t.Field)).ShouldBe([("ar", "description"), ("en", "title")], ignoreOrder: true);   // the Arabic title exists; alt text is not the archive's
        result.Value.Keywords.Single(k => k.Name == "كرة القدم").ArchiveKey.ShouldBe(known.ArchiveKey);
        result.Value.Keywords.Single(k => k.Name == "Stadium").Known.ShouldBeFalse();
        await _store.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
        asset.Descriptions().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_job_that_is_running_or_failed_says_so()
    {
        var asset = Asset();
        _describer.OutcomeAsync("run", Arg.Any<CancellationToken>()).Returns(new AiOutcome(AiOutcome.Running, null, null, [], []));
        _describer.OutcomeAsync("bad", Arg.Any<CancellationToken>()).Returns(new AiOutcome(AiOutcome.Failed, "no model", null, [], []));
        var handler = new GetDescribeHandler(_store, Guard, Caller(), _describer);

        (await handler.Handle(new GetDescribeQuery(asset.Id, "run"), Ct)).Value.Status.ShouldBe(AiOutcome.Running);
        var failed = (await handler.Handle(new GetDescribeQuery(asset.Id, "bad"), Ct)).Value;
        (failed.Status, failed.Message).ShouldBe((AiOutcome.Failed, "no model"));
    }

    private AcceptSuggestionHandler Accept(ArchiveCaller caller) =>
        new(_store, Guard, caller, new TermMapper(_store, _clock), new ActivityLog(_store, caller, _clock));

    [Fact]
    public async Task Accepting_fills_gaps_never_overwrites_and_maps_new_keywords_for_curation()
    {
        var asset = Asset(texts: [new("ar", "عنوان", null)]);
        var caller = Caller();
        var added = new List<object>();
        _store.When(s => s.Add(Arg.Any<object>())).Do(c => added.Add(c.Arg<object>()));

        var result = await Accept(caller).Handle(new AcceptSuggestionCommand(asset.Id,
            [new AcceptedText("ar", "عنوان بديل", "وصف جديد"), new AcceptedText("en", "Title", "A description")], [new NamedConcept("Stadium", "en")]), Ct);

        result.IsSuccess.ShouldBeTrue();
        asset.Titles()["ar"].ShouldBe("عنوان");                 // the curator's title stays
        asset.Descriptions()["ar"].ShouldBe("وصف جديد");        // the gap is filled
        asset.Titles()["en"].ShouldBe("Title");
        asset.KeywordList.Count.ShouldBe(1);
        added.OfType<TermMapping>().Single().NeedsCuration.ShouldBeTrue();
        added.OfType<ActivityEntry>().Single().Kind.ShouldBe(ActivityKinds.Curated);
        await _store.Received(1).SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Accepting_a_description_without_a_title_is_refused_and_nothing_is_saved()
    {
        var asset = Asset(texts: [new("ar", "عنوان", null)]);

        var result = await Accept(Caller()).Handle(new AcceptSuggestionCommand(asset.Id, [new AcceptedText("en", null, "Only a description")], null), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        await _store.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Accepting_nothing_new_changes_nothing_and_a_non_curator_is_refused()
    {
        var asset = Asset(texts: [new("ar", "عنوان", null)]);
        (await Accept(Caller()).Handle(new AcceptSuggestionCommand(asset.Id, [new AcceptedText("ar", "عنوان آخر", null)], null), Ct)).IsSuccess.ShouldBeTrue();
        await _store.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
        (await Accept(Caller(curator: false)).Handle(new AcceptSuggestionCommand(asset.Id, [new AcceptedText("en", "T", null)], null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }
}
