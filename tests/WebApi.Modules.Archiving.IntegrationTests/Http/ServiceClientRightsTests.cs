using soft.square.net.WebApi.Modules.Archiving.Web;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Http;

/// <summary>What the module asks the host to grant its service client in each tenant: narrow Storage rights, never <c>storage.admin</c>.</summary>
public sealed class ServiceClientRightsTests
{
    [Fact]
    public void TheServiceClientAsksForTheNarrowReadRightAndNeverForAdmin()
    {
        var rights = ArchivingModule.Declared.ServiceClient!.Permissions;

        rights.ShouldContain("storage.archive-read");
        rights.ShouldContain("storage.lifecycle");
        rights.ShouldNotContain("storage.admin");
    }
}
