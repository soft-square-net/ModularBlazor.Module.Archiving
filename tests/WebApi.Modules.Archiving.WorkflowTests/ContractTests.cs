using System.Net.Http.Json;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;
using soft.square.net.WebApi.Modules.Archiving.Web;
using soft.square.net.WebApi.Workflows.Testing;

namespace soft.square.net.WebApi.Modules.Archiving.WorkflowTests;

/// <summary>The platform's contract test kit, over the archive's real routes: once per action and per event.</summary>
public sealed class ContractTests : IAsyncLifetime
{
    private ArchiveHost _host = null!;

    public async ValueTask InitializeAsync() => _host = await ArchiveHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Theory]
    [InlineData(RequestWorkflowNames.ApproveAction)]
    [InlineData(RequestWorkflowNames.DenyAction)]
    public Task AnActionMeetsTheCommandContract(string action) =>
        WorkflowCommandContract.VerifyAsync(new DecideHarness(_host, action), TestContext.Current.CancellationToken);

    [Fact]
    public Task TheApproversRouteMeetsItsContract() =>
        WorkflowApproversContract.VerifyAsync(new ApproversHarness(_host), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(RequestWorkflowNames.Awaiting)]
    [InlineData(RequestWorkflowNames.Closed)]
    public Task AnEventMeetsTheEventContract(string happening) =>
        WorkflowEventContract.VerifyAsync(new EventHarness(_host, happening), TestContext.Current.CancellationToken);

    private static async Task<string> SnapshotOf(ArchiveHost host, string record)
    {
        var request = await host.ReadAsync(Guid.Parse(record.Split(':')[2]));
        return $"{request.State}/{request.Version}/{request.RunId}/{request.CentralBy}";
    }

    private static WorkflowCommandEnvelope Decision(AccessRequest request, string runId, string person) =>
        new(Guid.NewGuid().ToString("n"), runId, ArchiveHost.Record(request), RequestWorkflowNames.Area, request.Version, new(person, "task1"), null);

    private sealed class ApproversHarness(ArchiveHost host) : IWorkflowApproversHarness
    {
        public ModuleManifest Manifest => ArchivingModule.Declared;
        public string ActionKey => RequestWorkflowNames.ApproveAction;
        public int ActionVersion => 1;
        public string EngineId => ArchiveHost.Engine;

        public async Task<WorkflowApproversContractCase> ArrangeAsync(CancellationToken ct)
        {
            host.Reset();
            var (request, run) = await host.StartedAsync("a.jpg");
            var (other, _) = await host.StartedAsync("b.jpg");
            return new(ArchiveHost.Record(request), run, RequestWorkflowNames.Area, ArchiveHost.Record(other), "finance", []);
        }

        public async Task<WorkflowApproversReply> SendAsync(string callerId, WorkflowApproversRequest request, CancellationToken ct)
        {
            var answer = await host.SendAsync($"workflow/requests/{request.Record.Split(':')[2]}/approvers", callerId, request);
            return new((int)answer.StatusCode, answer.IsSuccessStatusCode ? await answer.Content.ReadFromJsonAsync<WorkflowApproversResponse>(ct) : null);
        }

        public Task<string> SnapshotAsync(string record, CancellationToken ct) => SnapshotOf(host, record);

        public Task RevokeEngineAsync(WorkflowApproversContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(ArchiveHost.Tenant, ArchiveHost.Engine, ArchivingPermissions.WorkflowCommand);
            return Task.CompletedTask;
        }
    }

    private sealed class DecideHarness(ArchiveHost host, string action) : IWorkflowCommandHarness
    {
        public ModuleManifest Manifest => ArchivingModule.Declared;
        public string ActionKey => action;
        public int ActionVersion => 1;
        public string EngineId => ArchiveHost.Engine;

        public async Task<WorkflowContractCase> ArrangeAsync(CancellationToken ct)
        {
            host.Reset();
            var (request, run) = await host.StartedAsync("a.jpg");
            var (other, _) = await host.StartedAsync("b.jpg");
            return new(Decision(request, run, ArchiveHost.Archivist), ArchiveHost.Record(other), "finance", "olga");
        }

        public async Task<WorkflowContractReply> SendAsync(string callerId, WorkflowCommandEnvelope command, CancellationToken ct)
        {
            var answer = await host.SendAsync($"workflow/requests/{command.Record.Split(':')[2]}/{action}", callerId, command);
            return new((int)answer.StatusCode, answer.IsSuccessStatusCode ? await answer.Content.ReadFromJsonAsync<WorkflowCommandResponse>(ct) : null);
        }

        public Task<string> SnapshotAsync(string record, CancellationToken ct) => SnapshotOf(host, record);

        public Task RevokeDeciderAsync(WorkflowContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(ArchiveHost.Tenant, ArchiveHost.Archivist, ArchivingPermissions.CentralApprove);
            return Task.CompletedTask;
        }

        public Task RevokeEngineAsync(WorkflowContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(ArchiveHost.Tenant, ArchiveHost.Engine, ArchivingPermissions.WorkflowCommand);
            return Task.CompletedTask;
        }
    }

    private sealed class EventHarness(ArchiveHost host, string happening) : IWorkflowEventHarness
    {
        public ModuleManifest Manifest => ArchivingModule.Declared;
        public string EventKey => happening;
        public int EventVersion => 1;
        public string EngineId => ArchiveHost.Engine;

        public async Task<WorkflowEventContractCase> ArrangeAsync(CancellationToken ct)
        {
            host.Reset();
            if (happening == RequestWorkflowNames.Awaiting)
            {
                var filed = await host.AwaitingAsync("a.jpg");
                var another = await host.AwaitingAsync("b.jpg");
                return new(await host.NoticeAsync(filed.Id, happening), null, ArchiveHost.Record(another), "finance");
            }

            // "closed" is announced when a request is decided or taken back while a run waits: cancel one that is waiting.
            var (request, run) = await host.StartedAsync("a.jpg");
            var (other, _) = await host.StartedAsync("b.jpg");
            await host.CancelAsync(request.Id);
            return new(await host.NoticeAsync(request.Id, happening), run, ArchiveHost.Record(other), "finance");
        }

        public async Task<WorkflowEventReply> SendAsync(string callerId, WorkflowEventConfirmRequest request, CancellationToken ct)
        {
            var answer = await host.SendAsync($"workflow/requests/{request.Record.Split(':')[2]}/{happening}", callerId, request);
            return new((int)answer.StatusCode, answer.IsSuccessStatusCode ? await answer.Content.ReadFromJsonAsync<WorkflowEventConfirmation>(ct) : null);
        }

        public Task<string> SnapshotAsync(string record, CancellationToken ct) => SnapshotOf(host, record);

        public Task RevokeEngineAsync(WorkflowEventContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(ArchiveHost.Tenant, ArchiveHost.Engine, ArchivingPermissions.WorkflowCommand);
            return Task.CompletedTask;
        }
    }
}
