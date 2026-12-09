using Carter;
using Central = soft.square.net.WebApi.Modules.Archiving.Web.Central;
using ConnectorRoutes = soft.square.net.WebApi.Modules.Archiving.Web.Connector;
using RequestRoutes = soft.square.net.WebApi.Modules.Archiving.Web.Requests;
using Records = soft.square.net.WebApi.Modules.Archiving.Web.Records;
using Retention = soft.square.net.WebApi.Modules.Archiving.Web.Retention;
using Explorer = soft.square.net.WebApi.Modules.Archiving.Web.Explorer;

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
        Central.ImportLegacyManifest.Map(central);
        Central.ListActivity.Map(central);
        Central.ListMappings.Map(central);
        Central.ConfirmMapping.Map(central);
        Central.BrowseCollectionsCentral.Map(central);
        Central.DownloadAssetCentral.Map(central);
        Central.RestoreAsset.Map(central);
        Central.ListRestores.Map(central);
        Central.CancelRestore.Map(central);
        Central.GetStorageCosts.Map(central);
        Central.CopyTicketCentral.Map(central);
        Central.ReindexAssets.Map(central);
        Central.StartDescribe.Map(central);
        Central.GetDescribe.Map(central);
        Central.AcceptSuggestion.Map(central);
        // Access requests (A7): the owner decides, then the central unit; the grant is timed.
        RequestRoutes.CreateAccessRequest.Map(central);
        RequestRoutes.ListAccessRequests.Map(central);
        RequestRoutes.GetAccessRequest.Map(central);
        RequestRoutes.OwnerDecision.Map(central);
        RequestRoutes.CentralDecision.Map(central);
        RequestRoutes.CancelAccessRequest.Map(central);
        RequestRoutes.RevokeAccessRequest.Map(central);

        // Takedowns, holds, retention and purges (A8).
        Retention.ReceiveNotice.Map(central);
        Retention.ReinstateAsset.Map(central);
        Retention.ListHolds.Map(central);
        Retention.PlaceHold.Map(central);
        Retention.ReleaseHold.Map(central);
        Retention.ListPolicies.Map(central);
        Retention.SetPolicy.Map(central);
        Retention.RunSweep.Map(central);
        Retention.ListPurgeRequests.Map(central);
        Retention.RequestPurge.Map(central);
        Retention.ApprovePurge.Map(central);
        Retention.ApprovePurgeByWorkflow.Map(central);
        Retention.RejectPurge.Map(central);
        Retention.ListOwnerPurges.Map(central);
        Retention.OwnerApprovePurge.Map(central);
        Retention.OwnerRejectPurge.Map(central);

        // The Files explorer's "Central archive" place (Storage's place contract): answers 404 where the tenant has none.
        var explorer = app.MapGroup("/explorer").WithTags("Explorer").AddEndpointFilter<ArchivingProblemsFilter>();
        Explorer.ExplorerPlace.Map(explorer);
        Explorer.ExplorerList.Map(explorer);
        Explorer.ExplorerChildren.Map(explorer);
        Explorer.ExplorerCommand.Map(explorer);

        // The publication's connector to the central archive (Archiving:Mode = Connector, the default): every endpoint answers 404 in the archive's own tenant.
        var connector = app.MapGroup("/connector").WithTags("Connector").AddEndpointFilter<ArchivingProblemsFilter>();
        ConnectorRoutes.Status.Map(connector);
        ConnectorRoutes.ListRules.Map(connector);
        ConnectorRoutes.SaveRule.Map(connector);
        ConnectorRoutes.DeleteRule.Map(connector);
        ConnectorRoutes.DepositFiles.Map(connector);
        ConnectorRoutes.SendDeposits.Map(connector);
        ConnectorRoutes.GetBackfill.Map(connector);
        ConnectorRoutes.StartBackfill.Map(connector);
        ConnectorRoutes.RunBackfill.Map(connector);
        ConnectorRoutes.ControlBackfill.Map(connector);
        ConnectorRoutes.ListDeposits.Map(connector);
        ConnectorRoutes.GetDepositStatus.Map(connector);
        ConnectorRoutes.GetLog.Map(connector);
        ConnectorRoutes.BrowseCollections.Map(connector);
        ConnectorRoutes.BrowseCatalog.Map(connector);
        ConnectorRoutes.BrowseAsset.Map(connector);
        ConnectorRoutes.DownloadAsset.Map(connector);
        ConnectorRoutes.UseInPost.Map(connector);
        ConnectorRoutes.ListCopies.Map(connector);
        ConnectorRoutes.CheckCopies.Map(connector);
        ConnectorRoutes.DismissCopy.Map(connector);
        Retention.ListNotices.Map(connector);
        Retention.SendNotices.Map(connector);
        Retention.ListOwnPurges.Map(connector);
        Retention.ApproveOwnPurge.Map(connector);
        Retention.RejectOwnPurge.Map(connector);
        RequestRoutes.RequestAccess.Map(connector);
        RequestRoutes.MyRequests.Map(connector);
        RequestRoutes.IncomingRequests.Map(connector);
        RequestRoutes.DecideIncoming.Map(connector);
        RequestRoutes.RevokeIncoming.Map(connector);
        RequestRoutes.CancelMyRequest.Map(connector);

        // The archive as a workflow provider of the domain "archive" (/api/archiving/workflow/...): the engine's own identity calls these.
        RequestRoutes.RequestWorkflowRoutes.Map(app);
    }
}
