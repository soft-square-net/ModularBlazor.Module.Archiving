using System.Text.Json;
using Mediator;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;

namespace soft.square.net.WebApi.Modules.Archiving.WorkflowTests;

/// <summary>The explorer place's real routes on a test server: the permission, the 404 where there is no place, the JSON Storage's explorer reads.</summary>
public sealed class ExplorerRouteTests : IAsyncLifetime
{
    private ArchiveHost _host = null!;
    private const string Reader = "reader";

    public async ValueTask InitializeAsync()
    {
        _host = await ArchiveHost.StartAsync();
        _host.Grants.Add(ArchiveHost.Tenant, Reader, ArchivingPermissions.Browse, AccessScope.Tenant);
        _host.Sender.Send(Arg.Any<GetConnectorStatusQuery>(), Arg.Any<CancellationToken>()).Returns(Ardalis.Result.Result<ConnectorStatus>.Success(
            new ConnectorStatus("Connector", true, true, "archive", false, 0, 0, 0, 0, 0, true, true, true, false)));
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<HttpResponseMessage> GetAsync(string path, string? user = Reader, string? language = null) =>
        _host.SendAsync("explorer/" + path, user, null, HttpMethod.Get, language);

    [Fact]
    public async Task ASignedInCallerWithoutTheRightToBrowseHasNoPlace()
    {
        (await GetAsync("place", user: "nobody")).StatusCode.ShouldBe(System.Net.HttpStatusCode.Forbidden);
        (await GetAsync("place", user: null)).StatusCode.ShouldBe(System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ThePlaceIsTheJsonTheExplorerReads()
    {
        var response = await GetAsync("place", language: "ar-EG,ar;q=0.9");

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("id").GetString().ShouldBe("archive");
        json.RootElement.GetProperty("name").GetString().ShouldBe("الأرشيف المركزي");
        json.RootElement.GetProperty("menuItems").EnumerateArray().Select(m => m.GetProperty("id").GetString()).ShouldBe(["request-access", "use-in-post"]);
    }

    [Fact]
    public async Task ATenantThatIsNotAConnectorGets404()
    {
        _host.Sender.Send(Arg.Any<GetConnectorStatusQuery>(), Arg.Any<CancellationToken>()).Returns(Ardalis.Result.Result<ConnectorStatus>.Success(
            new ConnectorStatus("Central", false, false, null, false, 0, 0, 0, 0, 0, false, false, false, false)));

        (await GetAsync("place")).StatusCode.ShouldBe(System.Net.HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AFolderThatCannotBeListedAnswersTheReasonAsAProblem()
    {
        _host.Sender.Send(Arg.Any<BrowseCollectionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Ardalis.Result.Result<IReadOnlyList<BrowseCollection>>.Forbidden("No active agreement."));

        var response = await GetAsync("list");

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("No active agreement.");
    }

    [Fact]
    public async Task ACommandOnAFileAsksForTheFolderFirst()
    {
        var asset = Guid.NewGuid();

        var response = await _host.SendAsync("explorer/command", Reader,
            new { command = "use-in-post", items = new[] { new { id = "a:" + asset, name = "x.jpg", kind = "file" } } });

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("ask").GetProperty("dialog").GetString().ShouldBe("Module.Storage/pick-folder");
    }
}
