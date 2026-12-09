using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;
using soft.square.net.WebApi.Modules.Archiving.Web.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.WorkflowTests;

/// <summary>
/// The archive's real workflow routes on a test server, in the archive tenant. What the platform's host provides is stood in for: sign-in (a
/// header names the caller), the tenant, grants, the domain's identity and the outbox (a row in the module's own context, so a notice is
/// saved with its change or not at all).
/// </summary>
public sealed class ArchiveHost : IAsyncDisposable
{
    public const string Engine = "workflow-archive";
    public const string Tenant = "archive";
    public const string Archivist = "arch";
    public static readonly string Central = AccessScope.Of("archive", "central");

    private readonly string _database = Path.Combine(Path.GetTempPath(), $"archiving-{Guid.NewGuid():n}.db");
    private WebApplication _app = null!;

    public Grants Grants { get; } = new();

    /// <summary>The mediator behind the explorer place's routes (the route tests answer its queries).</summary>
    public Mediator.ISender Sender { get; } = NSubstitute.Substitute.For<Mediator.ISender>();

    public static async Task<ArchiveHost> StartAsync()
    {
        var host = new ArchiveHost();
        await host.StartCoreAsync();
        return host;
    }

    private async Task StartCoreAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var services = builder.Services;
        services.AddHttpContextAccessor();
        services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderSignIn>("test", null);
        services.AddAuthorization();
        services.AddSingleton(Grants);
        services.AddSingleton(Sender);
        services.AddScoped<soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer.CentralPlace>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddScoped<ITenantContext, HeaderTenant>();
        services.AddScoped<IAccessScopes, TestAccess>();
        services.AddSingleton<IWorkflowIdentities, ArchiveIdentity>();
        services.AddDbContext<ArchivingDbContext>(options => options.UseSqlite($"Data Source={_database};Default Timeout=30"));
        services.AddScoped<IIntegrationEvents, OutboxRows>();
        services.AddScoped<ICentralStore, CentralStore>();
        services.AddScoped<IRequestStore, RequestStore>();
        services.AddScoped<ArchiveCaller>();
        services.AddSingleton(TimeProvider.System);
        services.AddOptions<ArchivingOptions>();
        services.AddRequestServices();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        RequestWorkflowRoutes.Map(_app.MapGroup("/api/archiving"));
        var explorer = _app.MapGroup("/api/archiving/explorer");
        soft.square.net.WebApi.Modules.Archiving.Web.Explorer.ExplorerPlace.Map(explorer);
        soft.square.net.WebApi.Modules.Archiving.Web.Explorer.ExplorerList.Map(explorer);
        soft.square.net.WebApi.Modules.Archiving.Web.Explorer.ExplorerChildren.Map(explorer);
        soft.square.net.WebApi.Modules.Archiving.Web.Explorer.ExplorerCommand.Map(explorer);
        await _app.StartAsync();

        await InScopeAsync(async (db, _) =>
        {
            await db.Database.EnsureCreatedAsync();
            return await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        });
        Reset();
    }

    /// <summary>The rights of the happy path: whatever an earlier check took away comes back.</summary>
    public void Reset()
    {
        Grants.Add(Tenant, Engine, ArchivingPermissions.WorkflowCommand, AccessScope.Tenant);
        Grants.Add(Tenant, Archivist, ArchivingPermissions.CentralApprove, Central);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_database);
    }

    public async Task<T> InScopeAsync<T>(Func<ArchivingDbContext, IServiceProvider, Task<T>> work)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<DbContextOptions<ArchivingDbContext>>();
        await using var db = new ArchivingDbContext(context, new FixedTenant(Tenant));
        return await work(db, scope.ServiceProvider);
    }

    /// <summary>A request whose owner said yes: it waits for the central unit, and the notice that a workflow may start is in the outbox.</summary>
    public async Task<AccessRequest> AwaitingAsync(string name)
    {
        var file = $"{Guid.NewGuid():n}-{name}"; // each arrangement deposits a file of its own
        var id = await InScopeAsync(async (db, _) =>
        {
            var collection = await db.Collections.FirstOrDefaultAsync() ?? Collection.Open("owner", "Owner", ArchiveVisibility.Organization, null, DateTimeOffset.UtcNow);
            if (db.Entry(collection).State == EntityState.Detached) db.Add(collection);
            var asset = ArchiveAsset.Deposit(collection, file, 1, new(file, "image/jpeg", 10, new string('a', 64), "Agency", null, [], [], [], [], "ar", null, null, "publish"),
                ArchiveVisibility.Organization, null, false, "u1", DateTimeOffset.UtcNow);
            asset.Stored(Guid.NewGuid(), DateTimeOffset.UtcNow);
            db.Add(asset);
            var store = new RequestStore(db);
            var flow = new RequestFlow(store, new CentralStore(db), new OutboxRows(db, new FixedTenant(Tenant)),
                Options.Create(new ArchivingOptions { RequireCentralApproval = true }), TimeProvider.System);
            var request = flow.Open(asset, new("u9", "reader"), "why", null);
            flow.OwnerDecide(request, true, new("boss", "owner"), null, 7).ShouldBeNull();
            await db.SaveChangesAsync();
            return request.Id;
        });
        return await ReadAsync(id);
    }

    /// <summary>The requester takes the request back while it waits: the archive announces that the run is over.</summary>
    public Task CancelAsync(Guid id) => InScopeAsync(async (db, _) =>
    {
        var flow = new RequestFlow(new RequestStore(db), new CentralStore(db), new OutboxRows(db, new FixedTenant(Tenant)),
            Options.Create(new ArchivingOptions()), TimeProvider.System);
        var request = await db.AccessRequests.SingleAsync(r => r.Id == id);
        flow.Cancel(request, new("u9", "reader")).ShouldBeNull();
        return await db.SaveChangesAsync();
    });

    public Task<AccessRequest> ReadAsync(Guid id) => InScopeAsync((db, _) => db.AccessRequests.AsNoTracking().SingleAsync(r => r.Id == id));

    /// <summary>A pending request whose start the engine confirmed.</summary>
    public async Task<(AccessRequest Request, string RunId)> StartedAsync(string file)
    {
        var request = await AwaitingAsync(file);
        var runId = "wr" + Guid.NewGuid().ToString("n");
        (await ConfirmAsync(await NoticeAsync(request.Id, RequestWorkflowNames.Awaiting), runId)).EnsureSuccessStatusCode();
        return (await ReadAsync(request.Id), runId);
    }

    public async Task<WorkflowSignal> NoticeAsync(Guid id, string happening)
    {
        var rows = await InScopeAsync((db, _) => db.Set<OutboxMessage>().AsNoTracking().ToListAsync());
        return rows.Select(r => IntegrationEnvelope.Parse(r.Envelope))
            .Where(e => e.Type == WorkflowSignal.TypeOf(RequestWorkflowNames.Module))
            .Select(e => e.DataAs<WorkflowSignal>())
            .Single(n => n.Event == happening && n.Record.EndsWith(":" + id.ToString("D"), StringComparison.Ordinal));
    }

    public Task<HttpResponseMessage> SendAsync(string path, string? caller, object? body, HttpMethod? method = null, string? language = null)
    {
        var client = _app.GetTestClient();
        var request = new HttpRequestMessage(method ?? HttpMethod.Post, $"/api/archiving/{path}");
        if (caller is not null) request.Headers.Add("X-Test-User", caller);
        if (language is not null) request.Headers.Add("Accept-Language", language);
        request.Headers.Add("X-Tenant", Tenant);
        if (body is not null) request.Content = JsonContent.Create(body);
        return client.SendAsync(request);
    }

    public Task<HttpResponseMessage> ConfirmAsync(WorkflowSignal notice, string runId, string caller = Engine) =>
        SendAsync($"workflow/requests/{notice.Record.Split(':')[2]}/{notice.Event}", caller,
            new WorkflowEventConfirmRequest(notice.Occurrence, runId, notice.Record, notice.Area));

    public static string Record(AccessRequest request) => RequestWorkflowNames.Record(request.Id);

    private sealed class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers["X-Test-User"].ToString() is { Length: > 0 } user
                ? AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user)], "test")), "test"))
                : AuthenticateResult.NoResult());
    }

    private sealed class HeaderTenant(IHttpContextAccessor http) : ITenantContext
    {
        public TenantInfo? Tenant => http.HttpContext?.Request.Headers["X-Tenant"].ToString() is { Length: > 0 } id ? new FixedTenant(id).Tenant : null;
        public string? ResolvedBy => "header";
    }

    private sealed class FixedTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "test", id);
        public string? ResolvedBy => "test";
    }

    private sealed class ArchiveIdentity : IWorkflowIdentities
    {
        public string? ClientIdOf(string domain) => domain == RequestWorkflowNames.Domain ? Engine : null;
    }

    private sealed class TestAccess(IHttpContextAccessor http, ITenantContext tenant, Grants grants) : IAccessScopes
    {
        public string? UserId => http.HttpContext?.User.FindFirst("sub")?.Value;
        public string? ActorId => null;
        private string Here => tenant.Tenant!.Id;

        public Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default) => Task.FromResult(grants.Scopes(Here, UserId, permission).Any());

        public Task<bool> HasPermissionAsync(string permission, IReadOnlyCollection<string> resourceScopes, CancellationToken ct = default) =>
            UserHasPermissionAsync(UserId!, permission, resourceScopes, ct);

        public Task<IReadOnlyList<string>> ScopesAsync(string permission, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>([.. grants.Scopes(Here, UserId, permission)]);

        public Task<IReadOnlyCollection<string>> PermissionsAsync(CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> UserHasPermissionAsync(string userId, string permission, IReadOnlyCollection<string> resourceScopes, CancellationToken ct = default) =>
            Task.FromResult(grants.Scopes(Here, userId, permission).Any(scope => scope == AccessScope.Tenant || resourceScopes.Contains(scope)));
    }

    private sealed class PermissionHandler(IAccessScopes access) : AuthorizationHandler<PermissionRequirement>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            foreach (var permission in requirement.AnyOf)
                if (await access.HasPermissionAsync(permission))
                {
                    context.Succeed(requirement);
                    return;
                }
        }
    }

    private sealed class OutboxRows(ArchivingDbContext db, ITenantContext tenant) : IIntegrationEvents
    {
        public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null, string? orgId = null)
        {
            var envelope = new IntegrationEnvelope(Guid.NewGuid(), type, tenant.Tenant!.Id, subject, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("n"), "archiving",
                JsonSerializer.SerializeToElement(data, IntegrationEnvelope.JsonOptions), orgId, unitPath);
            db.Set<OutboxMessage>().Add(new OutboxMessage
            {
                Id = envelope.Id, Type = type, TenantId = envelope.TenantId, OccurredAt = envelope.OccurredAt,
                Envelope = JsonSerializer.Serialize(envelope, IntegrationEnvelope.JsonOptions)
            });
            return envelope;
        }
    }
}

public sealed class Grants
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Tenant, string User, string Permission, string Scope), bool> _all = new();

    public void Add(string tenant, string user, string permission, string scope) => _all[(tenant, user, permission, scope)] = true;

    public void Remove(string tenant, string user, string permission)
    {
        foreach (var key in _all.Keys.Where(k => k.Tenant == tenant && k.User == user && k.Permission == permission))
            _all.TryRemove(key, out _);
    }

    public IEnumerable<string> Scopes(string tenant, string? user, string permission) =>
        _all.Keys.Where(k => k.Tenant == tenant && k.User == user && k.Permission == permission).Select(k => k.Scope);
}
