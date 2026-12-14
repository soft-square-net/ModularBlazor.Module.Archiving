using Mediator;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Explorer;

/// <summary>The "Central archive" place of the Files explorer: where it is offered, what its rows and menus say, and the commands.</summary>
public class CentralPlaceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Daily = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Open = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Locked = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid Gone = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");

    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly CentralPlace _place;

    public CentralPlaceTests()
    {
        _place = new CentralPlace(_sender);
        Status(isConnector: true, configured: true, browse: true, download: true);
        _sender.Send(Arg.Any<BrowseCollectionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<BrowseCollection>>.Success([new BrowseCollection(Daily, "Daily", "daily", 3)]));
        _sender.Send(Arg.Any<BrowseCatalogQuery>(), Arg.Any<CancellationToken>()).Returns(Result<AssetPage>.Success(
            new AssetPage([Asset(Open, "cairo.jpg", originalsOpen: true), Asset(Locked, "secret.jpg", originalsOpen: false), Asset(Gone, "old.jpg", originalsOpen: true, AssetState.Withdrawn)], 3, 1, 200)));
    }

    private void Status(bool isConnector, bool configured, bool browse, bool download) =>
        _sender.Send(Arg.Any<GetConnectorStatusQuery>(), Arg.Any<CancellationToken>()).Returns(Result<ConnectorStatus>.Success(
            new ConnectorStatus(isConnector ? "Connector" : "Central", isConnector, configured, "archive", false, 0, 0, 0, 0, 0, true, browse, download, false)));

    private static AssetSummary Asset(Guid id, string name, bool originalsOpen, AssetState state = AssetState.Stored) =>
        new(id, Daily, "daily", "f-" + id, 1, name, "image/jpeg", 2048, state, "publications", "cc-by", originalsOpen,
            new Dictionary<string, string> { ["ar"] = "برج القاهرة", ["en"] = "Cairo tower" }, "ar", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));

    private static string Id(string prefix, Guid id) => prefix + id.ToString("D");

    [Fact]
    public async Task ThePlaceIsOfferedToAConnectorWithAnArchiveAndTheRightToBrowse()
    {
        var info = (await _place.PlaceAsync("ar", Ct)).Value!;

        info.Id.ShouldBe("archive");
        info.Name.ShouldBe("الأرشيف المركزي");
        info.MenuItems.Select(m => m.Id).ShouldBe([CentralPlace.RequestAccess, CentralPlace.UseInPost]);
        (await _place.PlaceAsync("en", Ct)).Value!.Name.ShouldBe("Central archive");
    }

    [Theory]
    [InlineData(false, true, true)]  // the archive's own tenant
    [InlineData(true, false, true)]  // no archive configured
    [InlineData(true, true, false)]  // no archiving.browse
    public async Task ThePlaceIsNotOfferedWithoutAConnectorAnArchiveOrTheRight(bool connector, bool configured, bool browse)
    {
        Status(connector, configured, browse, download: true);

        (await _place.PlaceAsync("ar", Ct)).Value.ShouldBeNull();
    }

    [Fact]
    public async Task TheRootListsTheCollectionsTheTenantMaySee()
    {
        var list = (await _place.ListAsync(null, null, "en", Ct)).Value;

        list.Folder.Id.ShouldBe("archive");
        var row = list.Items.Single();
        (row.Id, row.Name, row.Kind).ShouldBe((Id("c:", Daily), "Daily", "folder"));
        row.Properties.Select(p => p.Value).ShouldContain("daily");
    }

    [Fact]
    public async Task ACollectionListsItsFilesWithoutTheWithdrawnOnesAndWithTheirDetails()
    {
        var list = (await _place.ListAsync(Id("c:", Daily), null, "ar", Ct)).Value;

        list.Folder.Name.ShouldBe("Daily");
        list.Path.Select(p => p.Id).ShouldBe(["archive", Id("c:", Daily)]);
        list.Items.Select(i => i.Name).ShouldBe(["cairo.jpg", "secret.jpg"]);
        var rows = list.Items[0].Properties.ToDictionary(p => p.Label, p => p.Value);
        rows["العنوان"].ShouldBe("برج القاهرة");
        rows["الجهة المالكة"].ShouldBe("daily");
        rows["الترخيص"].ShouldBe("cc-by");
        rows["الظهور"].ShouldBe("جهات محددة");
        rows["الأصل متاح"].ShouldBe("نعم");
    }

    [Fact]
    public async Task AnOpenFileOffersOpenDownloadAndUseAndALockedOneOnlyARequest()
    {
        var items = (await _place.ListAsync(Id("c:", Daily), null, "en", Ct)).Value.Items;

        items[0].Commands.ShouldBe([CentralPlace.Open, CentralPlace.Download, CentralPlace.UseInPost]);
        items[0].Icon.ShouldBeNull();
        items[1].Commands.ShouldBe([CentralPlace.RequestAccess]);
        items[1].Icon.ShouldBe("lock");
    }

    [Fact]
    public async Task AFileWhoseOriginalIsClosedButMayBeDownloadedByThisPublicationIsNotLocked()
    {
        // Its own file, or one with a granted request: the centre says so, whatever "originals open" says for others.
        _sender.Send(Arg.Any<BrowseCatalogQuery>(), Arg.Any<CancellationToken>()).Returns(Result<AssetPage>.Success(
            new AssetPage([Asset(Locked, "ours.jpg", originalsOpen: false) with { CanDownload = true }], 1, 1, 200)));

        var item = (await _place.ListAsync(Id("c:", Daily), null, "en", Ct)).Value.Items.Single();

        item.Commands.ShouldBe([CentralPlace.Open, CentralPlace.Download, CentralPlace.UseInPost]);
        item.Icon.ShouldBeNull();
    }

    [Fact]
    public async Task WithoutTheRightToDownloadNothingOffersADownload()
    {
        Status(true, true, browse: true, download: false);

        var items = (await _place.ListAsync(Id("c:", Daily), null, "en", Ct)).Value.Items;

        items.ShouldAllBe(i => i.Commands.SequenceEqual(new[] { CentralPlace.RequestAccess }));
    }

    [Fact]
    public async Task ASearchAtTheRootAsksTheWholeCatalogue()
    {
        var list = await _place.ListAsync(null, "cairo", "en", Ct);

        list.Value.Items.Count.ShouldBe(2);
        await _sender.Received().Send(Arg.Is<BrowseCatalogQuery>(q => q.Text == "cairo" && q.CollectionId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhatTheCentreRefusesIsRefusedHereToo()
    {
        _sender.Send(Arg.Any<BrowseCollectionsQuery>(), Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<BrowseCollection>>.Forbidden("No agreement."));

        var list = await _place.ListAsync(null, null, "en", Ct);

        list.Status.ShouldBe(ResultStatus.Forbidden);
        list.Errors.ShouldBe(["No agreement."]);
    }

    [Fact]
    public async Task TheTreeHasTheCollectionsAndNothingBelowThem()
    {
        (await _place.ChildrenAsync("archive", Ct)).Value.Single().Id.ShouldBe(Id("c:", Daily));
        (await _place.ChildrenAsync(null, Ct)).Value.Count.ShouldBe(1);
        (await _place.ChildrenAsync(Id("c:", Daily), Ct)).Value.ShouldBeEmpty();
    }

    private static PlaceCommandRequestDto Cmd(string command, Guid asset, string? args = null) =>
        new(command, null, [new PlaceItemRefDto(Id("a:", asset), "cairo.jpg", "file")], args is null ? null : JsonDocument.Parse(args).RootElement);

    [Theory]
    [InlineData(CentralPlace.Open)]
    [InlineData(CentralPlace.Download)]
    public async Task OpenAndDownloadGiveThePresignedLink(string command)
    {
        _sender.Send(Arg.Is<DownloadAssetCommand>(c => c.AssetId == Open), Arg.Any<CancellationToken>())
            .Returns(Result<DownloadGrant>.Success(new DownloadGrant("https://s3.test/x?sig=1", DateTimeOffset.UtcNow.AddMinutes(5), "cairo.jpg")));

        var result = await _place.CommandAsync(Cmd(command, Open), "en", Ct);

        result.Value.Open.ShouldBe("https://s3.test/x?sig=1");
        result.Value.Opens.ShouldBe(["https://s3.test/x?sig=1"]);
    }

    [Fact]
    public async Task SeveralSelectedFilesAllGetTheirLinks()
    {
        var second = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000a2");
        _sender.Send(Arg.Is<DownloadAssetCommand>(c => c.AssetId == Open), Arg.Any<CancellationToken>())
            .Returns(Result<DownloadGrant>.Success(new DownloadGrant("https://s3.test/1", DateTimeOffset.UtcNow.AddMinutes(5), "a.jpg")));
        _sender.Send(Arg.Is<DownloadAssetCommand>(c => c.AssetId == second), Arg.Any<CancellationToken>())
            .Returns(Result<DownloadGrant>.Success(new DownloadGrant("https://s3.test/2", DateTimeOffset.UtcNow.AddMinutes(5), "b.jpg")));
        var request = new PlaceCommandRequestDto(CentralPlace.Download, null,
            [new PlaceItemRefDto(Id("a:", Open), "a.jpg", "file"), new PlaceItemRefDto(Id("a:", second), "b.jpg", "file")], null);

        var result = (await _place.CommandAsync(request, "en", Ct)).Value;

        result.Open.ShouldBe("https://s3.test/1");
        result.Opens.ShouldBe(["https://s3.test/1", "https://s3.test/2"]);
    }

    [Fact]
    public async Task OneRefusedFileOfSeveralOpensNothing()
    {
        var second = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000a2");
        _sender.Send(Arg.Is<DownloadAssetCommand>(c => c.AssetId == Open), Arg.Any<CancellationToken>())
            .Returns(Result<DownloadGrant>.Success(new DownloadGrant("https://s3.test/1", DateTimeOffset.UtcNow.AddMinutes(5), "a.jpg")));
        _sender.Send(Arg.Is<DownloadAssetCommand>(c => c.AssetId == second), Arg.Any<CancellationToken>()).Returns(Result<DownloadGrant>.Forbidden("Not open to this publication."));
        var request = new PlaceCommandRequestDto(CentralPlace.Open, null,
            [new PlaceItemRefDto(Id("a:", Open), "a.jpg", "file"), new PlaceItemRefDto(Id("a:", second), "b.jpg", "file")], null);

        var result = await _place.CommandAsync(request, "en", Ct);

        result.Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task ADownloadTheCentreRefusesShowsItsReason()
    {
        _sender.Send(Arg.Any<DownloadAssetCommand>(), Arg.Any<CancellationToken>()).Returns(Result<DownloadGrant>.Forbidden("Not open to this publication."));

        var result = await _place.CommandAsync(Cmd(CentralPlace.Download, Locked), "en", Ct);

        result.Status.ShouldBe(ResultStatus.Forbidden);
        result.Errors.ShouldBe(["Not open to this publication."]);
    }

    [Fact]
    public async Task RequestAccessAsksForTheReasonFirstThenSendsTheRequest()
    {
        var first = (await _place.CommandAsync(Cmd(CentralPlace.RequestAccess, Locked), "en", Ct)).Value;
        first.Ask!.Dialog.ShouldBe("Module.Archiving/request-access");
        await _sender.DidNotReceive().Send(Arg.Any<RequestAccessCommand>(), Arg.Any<CancellationToken>());

        _sender.Send(Arg.Any<RequestAccessCommand>(), Arg.Any<CancellationToken>()).Returns(Result<AccessRequestDto>.Success(Request("Pending")));
        var second = (await _place.CommandAsync(Cmd(CentralPlace.RequestAccess, Locked, """{"reason":"for the front page","days":7}"""), "en", Ct)).Value;

        second.Toast!.Text.ShouldContain("the owner decides first");
        await _sender.Received().Send(Arg.Is<RequestAccessCommand>(c => c.AssetId == Locked && c.Body.Reason == "for the front page" && c.Body.Days == 7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UseInAPostAsksForAFolderFirstThenCopies()
    {
        var folder = Guid.NewGuid();
        var first = (await _place.CommandAsync(Cmd(CentralPlace.UseInPost, Open), "en", Ct)).Value;
        first.Ask!.Dialog.ShouldBe("Module.Storage/pick-folder");

        _sender.Send(Arg.Any<UseInPostCommand>(), Arg.Any<CancellationToken>()).Returns(Result<CopyDto>.Success(Copy("cairo.jpg")));
        var second = (await _place.CommandAsync(Cmd(CentralPlace.UseInPost, Open, $$"""{"id":"{{folder}}","name":"Photos"}"""), "ar", Ct)).Value;

        second.Toast!.Text.ShouldBe("نُسخ «cairo.jpg» إلى ملفاتك.");
        await _sender.Received().Send(Arg.Is<UseInPostCommand>(c => c.AssetId == Open && c.Request.FolderId == folder), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnUnknownCommandOrNoFileDoesNothing()
    {
        (await _place.CommandAsync(Cmd("explode", Open), "en", Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await _place.CommandAsync(new PlaceCommandRequestDto("download", null, [new PlaceItemRefDto("c:" + Daily, "Daily", "folder")], null), "en", Ct)).Value.ShouldBe(new PlaceCommandResultDto());
    }

    [Theory]
    [InlineData("ar-EG,ar;q=0.9,en;q=0.8", "ar")]
    [InlineData("en-US", "en")]
    [InlineData("", "ar")]
    [InlineData(null, "ar")]
    [InlineData("*", "ar")]
    public void TheLanguageIsTheFirstOfTheHeaderAndArabicByDefault(string? header, string expected) =>
        PlaceTexts.LanguageOf(header).ShouldBe(expected);

    private static AccessRequestDto Request(string state) => (AccessRequestDto)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AccessRequestDto)) with { State = state };
    private static CopyDto Copy(string name) => (CopyDto)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CopyDto)) with { FileName = name };
}
