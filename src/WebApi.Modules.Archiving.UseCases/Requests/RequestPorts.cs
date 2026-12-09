using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

/// <summary>What a list of access requests asks for; every part optional.</summary>
/// <param name="RequesterTenant">Only the requests this publication made.</param>
/// <param name="OwnerTenant">Only the requests for this publication's files.</param>
/// <param name="AwaitingCentral">Only the requests whose owner said yes and that wait for the central unit.</param>
public sealed record RequestFilter(RequestState? State, Guid? AssetId, string? RequesterTenant, string? OwnerTenant, bool AwaitingCentral, int Skip, int Take);

/// <summary>The access requests of the central archive (the archive tenant's database) and its unit of work. Shares the context with <c>ICentralStore</c>.</summary>
public interface IRequestStore
{
    Task<AccessRequest?> RequestAsync(Guid id, CancellationToken ct);

    /// <summary>The request of this publication for this file that is still waiting.</summary>
    Task<AccessRequest?> PendingAsync(Guid assetId, string requesterTenant, CancellationToken ct);

    /// <summary>The newest approved request of this publication for this file that still runs at <paramref name="now"/>; null when none.</summary>
    Task<AccessRequest?> ActiveGrantAsync(Guid assetId, string requesterTenant, DateTimeOffset now, CancellationToken ct);

    /// <summary>A page of requests, the newest first, and how many match.</summary>
    Task<(IReadOnlyList<AccessRequest> Requests, int Total)> ListAsync(RequestFilter filter, CancellationToken ct);

    Task<RequestOccurrence?> OccurrenceAsync(string id, CancellationToken ct);

    Task<RequestCommand?> AppliedAsync(string commandId, CancellationToken ct);

    void Add<T>(T entity) where T : class;

    Task SaveAsync(CancellationToken ct);

    /// <summary>Saves; false (every staged change dropped) when a unique key was taken or a row changed meanwhile: the caller looks again.</summary>
    Task<bool> TrySaveAsync(CancellationToken ct);
}
