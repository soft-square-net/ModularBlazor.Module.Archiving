using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Runs;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;
using Names = soft.square.net.WebApi.Modules.Archiving.UseCases.Requests.RequestWorkflowNames;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Requests;

/// <summary>
/// What the archive tells the workflow engine about access requests: a workflow provider of the domain <c>archive</c> (the host lists
/// it with <c>Elsa:Providers:archive = archiving</c>). The engine starts a run when the owner said yes and the central step is due
/// (<c>awaiting</c>), asks whoever holds <c>archiving.central.approve</c> on the request's collection (or on <c>archive:central</c>), and carries out
/// the answer with the actions <c>approve</c> and <c>deny</c>. Nothing in the engine is specific to the archive, and the archive works without
/// it: the same decision is made on the Requests page.
/// </summary>
public static class RequestWorkflowDeclaration
{
    public static ModuleWorkflows Declared { get; } = new(new(Names.Domain, Titles("Central archive", "الأرشيف المركزي")), ArchivingPermissions.WorkflowCommand)
    {
        RecordTypes = [new(Names.RecordType, Titles("Access request", "طلب وصول"))],
        Actions =
        [
            Decision(Names.ApproveAction, "approved", Titles("Approve the access request", "الموافقة على طلب الوصول"), Titles("Approved", "موافق عليه")) with
            {
                // Who may decide: "Ask user" in a workflow names this action ("Approvers of this record").
                ApproversPath = "workflow/requests/{id}/approvers"
            },
            Decision(Names.DenyAction, "denied", Titles("Refuse the access request", "رفض طلب الوصول"), Titles("Refused", "مرفوض"))
        ],
        Events =
        [
            new(Names.Awaiting, 1, Names.RecordType, WorkflowEventKinds.Start, "workflow/requests/{id}/awaiting",
                Titles("Central decision due", "قرار الأرشيف المركزي مستحق"))
            {
                // "version" is how the engine learns which version of the record its first command acts on.
                PayloadSchema = Schema("""{ "type": "object", "required": ["version"], "properties": { "version": { "type": "integer" } } }""")
            },
            new(Names.Closed, 1, Names.RecordType, WorkflowEventKinds.Signal, "workflow/requests/{id}/closed",
                Titles("Request ended", "انتهى الطلب"))
            {
                PayloadSchema = Schema("""{ "type": "object", "required": ["version"], "properties": { "version": { "type": "integer" } } }""")
            }
        ],
        DefaultWorkflows = ["Workflows/archiving-access-request.v1.json"]
    };

    /// <summary>An action that records the central unit's decision. Both need the same permission.</summary>
    private static WorkflowActionDefinition Decision(string key, string outcome, Dictionary<string, string> titles, Dictionary<string, string> outcomeTitles) =>
        new(key, 1, Names.RecordType, $"workflow/requests/{{id}}/{key}", titles, [new(outcome, outcomeTitles)])
        {
            DecisionPermission = ArchivingPermissions.CentralApprove,
            DecisionRequired = true,
            InputSchema = Schema("""
                {
                  "type": "object",
                  "properties": {
                    "note": { "type": "string", "maxLength": 500, "x-titles": { "en": "Note", "ar": "ملاحظة" } }
                  }
                }
                """)
        };

    private static Dictionary<string, string> Titles(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    // Cloned: the host copies the declaration after the document that read it is gone.
    private static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

/// <summary>What the platform's guards read of an access request, in the archive tenant.</summary>
public sealed class RequestWorkflowRecords(IRequestStore requests) : IWorkflowCommandRecords
{
    public async Task<WorkflowRecordState?> FindRecordAsync(RunRecordRef record, CancellationToken ct) =>
        Guid.TryParse(record.Id, out var id) && await requests.RequestAsync(id, ct) is { } request
            ? new WorkflowRecordState(request.RunId, Names.Area, [.. Names.Levels(request).SelectMany(level => level)])
            : null;

    public async Task<AppliedWorkflowCommand?> FindAppliedAsync(string commandId, CancellationToken ct) =>
        await requests.AppliedAsync(commandId, ct) is { } applied
            ? new AppliedWorkflowCommand(applied.RequestHash, JsonSerializer.Deserialize<WorkflowCommandResponse>(applied.Response, JsonSerializerOptions.Web)!)
            : null;
}

public static class RequestWorkflowServices
{
    /// <summary>The use cases' services (the flow every change goes through, the grant check) and the platform's guards, as they are.</summary>
    public static IServiceCollection AddRequestServices(this IServiceCollection services)
    {
        services.AddScoped<RequestFlow>();
        services.AddScoped<AccessGrants>();
        services.AddScoped<RequestNoticeItems>();
        services.AddScoped<RequestWorkflowRecords>();
        services.AddScoped<WorkflowCommandGuard>();
        services.AddScoped<WorkflowEventGuard>();
        services.AddScoped<WorkflowApproversGuard>();
        return services;
    }
}

/// <summary>
/// The module's side of the workflow contract, under <c>/api/archiving/workflow</c>. The platform's guards make the shared checks first (who
/// calls, the command id, the record's run and area, the person who decided and that they hold the permission); what is left is the archive's
/// own data and rules.
/// </summary>
public static class RequestWorkflowRoutes
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var workflow = app.MapGroup("/workflow").WithTags("Workflow").ExcludeFromDescription();
        foreach (var action in new[] { Names.ApproveAction, Names.DenyAction })
            workflow.MapPost($"/requests/{{id}}/{action}", (string id, WorkflowCommandEnvelope command, WorkflowCommandGuard guard, RequestWorkflowRecords records,
                        IRequestStore requests, RequestFlow flow, ITenantContext tenant, CancellationToken ct) =>
                    DecideAsync(action, id, command, guard, records, requests, flow, tenant, ct))
                .RequirePermission(ArchivingPermissions.WorkflowCommand);

        workflow.MapPost("/requests/{id}/approvers", (string id, WorkflowApproversRequest asked, WorkflowApproversGuard guard, RequestWorkflowRecords records,
                    IRequestStore requests, CancellationToken ct) => ApproversAsync(id, asked, guard, records, requests, ct))
            .RequirePermission(ArchivingPermissions.WorkflowCommand);

        foreach (var happening in new[] { Names.Awaiting, Names.Closed })
            workflow.MapPost($"/requests/{{id}}/{happening}", (string id, WorkflowEventConfirmRequest asked, WorkflowEventGuard guard, RequestWorkflowRecords records,
                        IRequestStore requests, CancellationToken ct) => ConfirmAsync(happening, id, asked, guard, records, requests, ct))
                .RequirePermission(ArchivingPermissions.WorkflowCommand);

        // The run record check: may this caller see the run of this record? Staff only, and only for the run stored on the request.
        workflow.MapGet("/" + IRunRecordAccess.Route, async (string type, string id, string runId, IRequestStore requests, UseCases.Central.ArchiveCaller caller, CancellationToken ct) =>
                type == Names.RecordType && Guid.TryParse(id, out var requestId) && await requests.RequestAsync(requestId, ct) is { RunId: { } stored } && stored == runId
                && await RequestRights.IsStaffAsync(caller, ct)
                    ? Results.NoContent()
                    : Results.NotFound())
            .RequireAuthorization();
    }

    /// <summary>The actions <c>approve</c> and <c>deny</c>, v1: the central step's decision, carried out for the person who answered the question.</summary>
    public static async Task<IResult> DecideAsync(string action, string id, WorkflowCommandEnvelope? command, WorkflowCommandGuard guard, RequestWorkflowRecords records,
        IRequestStore requests, RequestFlow flow, ITenantContext tenant, CancellationToken ct)
    {
        var check = await guard.CheckAsync(ArchivingModule.Declared, new(action, 1, id, command), records, ct);
        if (check.Refusal is { } refusal) return refusal.ToResult();
        if (check.Replay is { } replay) return Results.Ok(replay);
        var accepted = check.Accepted!;
        var envelope = accepted.Command;

        var request = await requests.RequestAsync(Guid.Parse(accepted.Record.Id), ct);
        if (request is null) return Results.NotFound();
        // The guard checked the person's permission. The version is the one the question was asked about.
        var decider = envelope.Decision!.UserId;
        if (request.Version != envelope.ExpectedVersion || !request.AwaitsCentral)
            return Results.Problem($"The request is {request.State}, version {request.Version}.", statusCode: StatusCodes.Status409Conflict);

        var approve = action == Names.ApproveAction;
        var note = envelope.Input is { ValueKind: JsonValueKind.Object } input && input.TryGetProperty("note", out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;
        var error = flow.CentralDecide(request, approve, new(decider, tenant.TenantId, null, null, null), note, byWorkflow: true);
        if (error is not null) return Results.Problem(error, statusCode: StatusCodes.Status409Conflict);

        var response = new WorkflowCommandResponse(approve ? "approved" : "denied", request.Version);
        // One transaction: the unique command id and the request's version decide between two saves at once.
        requests.Add(new RequestCommand
        {
            Id = Guid.NewGuid(), CommandId = envelope.CommandId, RequestHash = accepted.RequestHash,
            Response = JsonSerializer.Serialize(response, JsonSerializerOptions.Web), AppliedAt = flow.Now
        });
        if (await requests.TrySaveAsync(ct)) return Results.Ok(response);
        if (await records.FindAppliedAsync(envelope.CommandId, ct) is { } done && done.RequestHash == accepted.RequestHash)
            return Results.Ok(done.Response with { Replayed = true });
        return Results.Problem("The request changed meanwhile.", statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// The approvers route of <c>approve</c>: whoever holds <c>archiving.central.approve</c> on the request's collection (first) or on
    /// <c>archive:central</c> now. The engine applies the rule; the answer grants nothing.
    /// </summary>
    public static async Task<IResult> ApproversAsync(string id, WorkflowApproversRequest? asked, WorkflowApproversGuard guard, RequestWorkflowRecords records,
        IRequestStore requests, CancellationToken ct)
    {
        var check = await guard.CheckAsync(ArchivingModule.Declared, new(Names.ApproveAction, 1, id, asked), records, ct);
        if (check.Refusal is { } refusal) return refusal.ToResult();
        var accepted = check.Accepted!;
        var request = await requests.RequestAsync(Guid.Parse(accepted.Record.Id), ct);
        if (request is null) return Results.NotFound();
        return Results.Ok(accepted.Answer([.. Names.Levels(request).Select(level => (IReadOnlyList<string>)[.. level])], null, []));
    }

    /// <summary>The confirm route of the events <c>awaiting</c> (start) and <c>closed</c> (signal).</summary>
    public static async Task<IResult> ConfirmAsync(string happening, string id, WorkflowEventConfirmRequest? asked, WorkflowEventGuard guard,
        RequestWorkflowRecords records, IRequestStore requests, CancellationToken ct)
    {
        var check = await guard.CheckAsync(ArchivingModule.Declared, new(happening, 1, id, asked), records, ct);
        if (check.Refusal is { } refusal) return refusal.ToResult();
        var accepted = check.Accepted!;
        var starts = accepted.Event.Kind == WorkflowEventKinds.Start;

        // Only what this module raised, for this record.
        var occurrence = await requests.OccurrenceAsync(accepted.Request.Occurrence, ct);
        if (occurrence is null || occurrence.RequestId.ToString("D") != accepted.Record.Id || occurrence.Event != happening) return WorkflowRefusal.NotConfirmed.ToResult();
        var request = await requests.RequestAsync(occurrence.RequestId, ct);
        if (request is null) return WorkflowRefusal.NotConfirmed.ToResult();

        if (starts && occurrence.RunId is null)
        {
            // Decided or taken back before any workflow asked: there is nothing left to start.
            if (!request.AwaitsCentral) return WorkflowRefusal.NotConfirmed.ToResult();
            occurrence.RunId = request.RunId = accepted.Request.RunId;
            if (!await requests.TrySaveAsync(ct))
            {
                // Someone else's id, or a decision, came first: answer what is stored, or ask to be asked again.
                occurrence = await requests.OccurrenceAsync(accepted.Request.Occurrence, ct);
                if (occurrence?.RunId is null) return Results.Problem("The request changed meanwhile.", statusCode: StatusCodes.Status409Conflict);
                request = await requests.RequestAsync(occurrence.RequestId, ct);
                if (request is null) return WorkflowRefusal.NotConfirmed.ToResult();
            }
        }

        var payload = JsonSerializer.SerializeToElement(new { version = request.Version });
        return Results.Ok(new WorkflowEventConfirmation(starts ? occurrence.RunId! : accepted.Request.RunId, accepted.Record.ToString(), Names.Area,
            starts ? Names.Definition : null, payload));
    }
}
