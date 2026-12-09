using Carter;
using Central = soft.square.net.WebApi.Modules.Archiving.Web.Central;
using Records = soft.square.net.WebApi.Modules.Archiving.Web.Records;

namespace soft.square.net.WebApi.Modules.Archiving.Web;

/// <summary>
/// The module's route table, and its only Carter module (the runtime maps the Carter modules of the entry assembly,
/// under <c>/api/archiving</c>). Every endpoint is listed here once, in the order of the OpenAPI document.
/// </summary>
public sealed class ArchivingRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        var records = app.MapGroup("/records").WithTags("Records").AddEndpointFilter<ArchivingProblemsFilter>();
        Records.Search.Map(records);
        Records.GetById.Map(records);
        Records.GetSnapshot.Map(records);
        Records.Capture.Map(records);

        // The central archive (Archiving:Mode = Central): every endpoint answers 404 elsewhere.
        var central = app.MapGroup("/central").WithTags("Central").AddEndpointFilter<ArchivingProblemsFilter>();
        Central.GetStatus.Map(central);
        Central.Deposit.Map(central);
        Central.SearchCatalog.Map(central);
        Central.GetAsset.Map(central);
        Central.CurateAsset.Map(central);
        Central.NarrowAsset.Map(central);
        Central.WithdrawAsset.Map(central);
        Central.ListAgreements.Map(central);
        Central.ListCollections.Map(central);
        Central.RenameCollection.Map(central);
        Central.Sync.Map(central);
        Central.ListActivity.Map(central);
        Central.ListMappings.Map(central);
        Central.ConfirmMapping.Map(central);
    }
}
