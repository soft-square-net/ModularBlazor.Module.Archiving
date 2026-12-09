using soft.square.net.Module.Archiving.Place;
using soft.square.net.WebApi.Modules.Archiving.Client;

namespace soft.square.net.Module.Archiving.Tests.Place;

/// <summary>The Explorer place bridge: what the archive's API says becomes rows, details and menu entries.</summary>
public class CentralArchivePlaceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly IArchivingClient _api = Substitute.For<IArchivingClient>();
    private CentralArchivePlace Place => new(_api);

    private static AssetSummary Summary(Guid id, Guid collection, string name = "a.jpg") => new()
    {
        Id = id, CollectionId = collection, SourceTenantId = "acme", SourceFileId = "f", SourceVersion = 1, FileName = name, ContentType = "image/jpeg",
        Size = 10, Visibility = "organization", Licence = "cc-by", OriginalsOpen = true, Titles = new Dictionary<string, string> { ["ar"] = "عنوان", ["en"] = "Title" },
    };

    private static AssetDetail Detail(Guid id, bool canDownload = true, DateTimeOffset? withdrawn = null) => new()
    {
        Summary = Summary(id, Guid.NewGuid()), Sha256 = "x", Descriptions = new Dictionary<string, string> { ["ar"] = "وصف" }, Credit = "Photographer",
        Keywords = ["نقل"], CanDownload = canDownload, WithdrawnAt = withdrawn, WithdrawnReason = "rights",
    };

    [Fact]
    public void Ids_are_opaque_and_round_trip()
    {
        var id = Guid.NewGuid();
        CentralArchivePlace.TryAsset(CentralArchivePlace.AssetId(id), out var a).ShouldBeTrue();
        a.ShouldBe(id);
        CentralArchivePlace.TryCollection(CentralArchivePlace.CollectionId(id), out var c).ShouldBeTrue();
        c.ShouldBe(id);
        CentralArchivePlace.TryAsset(CentralArchivePlace.CollectionId(id), out _).ShouldBeFalse();
        CentralArchivePlace.TryAsset("a:nonsense", out _).ShouldBeFalse();
        CentralArchivePlace.TryAsset(null, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task The_place_is_offered_only_to_a_configured_connector_that_may_browse()
    {
        _api.GetConnectorStatusAsync(Arg.Any<CancellationToken>()).Returns(new ConnectorStatus { IsConnector = true, Configured = true, CanBrowse = true });
        (await Place.IsAvailableAsync(Ct)).ShouldBeTrue();
        _api.GetConnectorStatusAsync(Arg.Any<CancellationToken>()).Returns(new ConnectorStatus { IsConnector = true, Configured = true, CanBrowse = false });
        (await Place.IsAvailableAsync(Ct)).ShouldBeFalse();
        _api.GetConnectorStatusAsync(Arg.Any<CancellationToken>()).Returns(new ConnectorStatus { IsConnector = false, Configured = true, CanBrowse = true });
        (await Place.IsAvailableAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_root_lists_collections_as_folders()
    {
        var id = Guid.NewGuid();
        _api.BrowseCollectionsAsync(Arg.Any<CancellationToken>()).Returns([new BrowseCollection { Id = id, Name = "Acme", SourceTenantId = "acme", Assets = 3 }]);
        var rows = await Place.ListAsync(CentralArchivePlace.PlaceId, null, Ct);
        var row = rows.Single();
        row.IsFolder.ShouldBeTrue();
        row.Id.ShouldBe(CentralArchivePlace.CollectionId(id));
        (await Place.ChildrenAsync(CentralArchivePlace.PlaceId, Ct)).Count.ShouldBe(1);
        (await Place.ChildrenAsync(CentralArchivePlace.CollectionId(id), Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_collection_lists_its_assets_as_files()
    {
        var collection = Guid.NewGuid();
        var asset = Guid.NewGuid();
        _api.BrowseCatalogAsync(null, collection, null, null, null, 1, 100, Arg.Any<CancellationToken>())
            .Returns(new AssetPage { Assets = [Summary(asset, collection)], Total = 1, Page = 1, PageSize = 100 });
        var row = (await Place.ListAsync(CentralArchivePlace.CollectionId(collection), null, Ct)).Single();
        row.IsFolder.ShouldBeFalse();
        row.Id.ShouldBe(CentralArchivePlace.AssetId(asset));
        row.ParentId.ShouldBe(CentralArchivePlace.CollectionId(collection));
    }

    [Fact]
    public async Task Details_show_the_title_in_the_language_asked_and_the_rights()
    {
        var id = Guid.NewGuid();
        _api.BrowseAssetAsync(id, Arg.Any<CancellationToken>()).Returns(Detail(id));
        var rows = await Place.DetailsAsync(CentralArchivePlace.AssetId(id), "ar", Ct);
        rows.ShouldContain(new PlaceDetail("Title", "عنوان"));
        rows.ShouldContain(new PlaceDetail("Licence", "cc-by"));
        rows.ShouldContain(new PlaceDetail("Credit", "Photographer"));
        rows.Select(r => r.Label).ShouldNotContain("Withdrawn");
        (await Place.DetailsAsync("c:" + id, "ar", Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_menu_follows_the_right_to_download_and_a_withdrawn_asset_offers_nothing()
    {
        var id = Guid.NewGuid();
        _api.BrowseAssetAsync(id, Arg.Any<CancellationToken>()).Returns(Detail(id));
        var menu = await Place.MenuAsync(CentralArchivePlace.AssetId(id), canUseInPost: true, Ct);
        menu.Single(m => m.Id == CentralArchivePlace.DownloadCommand).Enabled.ShouldBeTrue();
        menu.Single(m => m.Id == CentralArchivePlace.UseInPostCommand).Enabled.ShouldBeTrue();
        menu.Single(m => m.Id == CentralArchivePlace.RequestAccessCommand).Enabled.ShouldBeFalse(); // nothing to ask for: the original is open

        (await Place.MenuAsync(CentralArchivePlace.AssetId(id), canUseInPost: false, Ct)).Single(m => m.Id == CentralArchivePlace.UseInPostCommand).Enabled.ShouldBeFalse();

        _api.BrowseAssetAsync(id, Arg.Any<CancellationToken>()).Returns(Detail(id, canDownload: false));
        var closed = await Place.MenuAsync(CentralArchivePlace.AssetId(id), true, Ct);
        closed.Where(m => m.Id != CentralArchivePlace.RequestAccessCommand).ShouldAllBe(m => !m.Enabled);
        closed.Single(m => m.Id == CentralArchivePlace.RequestAccessCommand).Enabled.ShouldBeTrue(); // the original is closed: it can be asked for

        _api.BrowseAssetAsync(id, Arg.Any<CancellationToken>()).Returns(Detail(id, withdrawn: DateTimeOffset.UnixEpoch));
        (await Place.MenuAsync(CentralArchivePlace.AssetId(id), true, Ct)).ShouldAllBe(m => !m.Enabled);
    }

    [Fact]
    public async Task Request_the_original_sends_the_reason_and_needs_one()
    {
        var id = Guid.NewGuid();
        _api.RequestAccessAsync(id, Arg.Any<RequestAccessBody>(), Arg.Any<CancellationToken>()).Returns(new AccessRequestDto { State = "Pending" });

        (await Place.RunAsync(CentralArchivePlace.RequestAccessCommand, CentralArchivePlace.AssetId(id), ct: Ct)).Message.ShouldContain("why");
        await _api.DidNotReceiveWithAnyArgs().RequestAccessAsync(default, default!, default);

        var done = await Place.RunAsync(CentralArchivePlace.RequestAccessCommand, CentralArchivePlace.AssetId(id), ct: Ct, reason: " for the paper ", days: 7);
        done.Message.ShouldContain("owner decides first");
        await _api.Received(1).RequestAccessAsync(id, Arg.Is<RequestAccessBody>(b => b.Reason == "for the paper" && b.Days == 7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Download_returns_the_presigned_link_and_use_in_a_post_needs_a_folder()
    {
        var id = Guid.NewGuid();
        _api.DownloadAssetAsync(id, Arg.Any<CancellationToken>()).Returns(new DownloadGrant { Url = "https://minio.test/x?sig=1", FileName = "a.jpg" });
        (await Place.RunAsync(CentralArchivePlace.DownloadCommand, CentralArchivePlace.AssetId(id), ct: Ct)).Url.ShouldBe("https://minio.test/x?sig=1");

        var noFolder = await Place.RunAsync(CentralArchivePlace.UseInPostCommand, CentralArchivePlace.AssetId(id), ct: Ct);
        noFolder.Copy.ShouldBeNull();
        noFolder.Message.ShouldNotBeNull();
        await _api.DidNotReceiveWithAnyArgs().UseInPostAsync(default, default!, default);

        var folder = Guid.NewGuid();
        _api.UseInPostAsync(id, Arg.Is<UseInPostRequest>(r => r.FolderId == folder && r.PostId == 7), Arg.Any<CancellationToken>()).Returns(new CopyDto { AssetId = id, FileName = "a.jpg" });
        (await Place.RunAsync(CentralArchivePlace.UseInPostCommand, CentralArchivePlace.AssetId(id), folder, 7, Ct)).Copy.ShouldNotBeNull();
    }

    [Fact]
    public async Task An_unknown_command_or_id_is_a_message_not_a_call()
    {
        var id = Guid.NewGuid();
        (await Place.RunAsync("explode", CentralArchivePlace.AssetId(id), ct: Ct)).Message.ShouldNotBeNull();
        (await Place.RunAsync(CentralArchivePlace.DownloadCommand, "c:" + id, ct: Ct)).Message.ShouldNotBeNull();
        await _api.DidNotReceiveWithAnyArgs().DownloadAssetAsync(default, default);
    }
}
