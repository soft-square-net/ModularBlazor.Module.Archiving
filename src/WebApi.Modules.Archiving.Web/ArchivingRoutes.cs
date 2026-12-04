using Carter;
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
    }
}
