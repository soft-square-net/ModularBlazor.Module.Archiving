using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Events;

/// <summary>
/// Takes a snapshot whenever Content's live version of a post changes: published, updated (a new version, translations,
/// filing) or taken down. A live change also reads the public version from Content right away, since Content keeps
/// only the current one; when that fails, the snapshot keeps the event and its text is marked missing (the event is
/// not retried for it). An event older than what the record has is dropped. Changes are saved by the platform with the
/// inbox row.
/// </summary>
public sealed class ContentPostHandler(IArchiveStore store, IContentReader content, TimeProvider clock, ILogger<ContentPostHandler> log)
    : IIntegrationEventHandler
{
    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        switch (envelope.Type)
        {
            case ArchivingEvents.PostPublished or ArchivingEvents.PostUpdated:
            {
                var data = envelope.DataAs<PostPublicationData>();
                var (record, isNew) = await RecordAsync(data.PostId, data.PublicId, now, ct);
                var live = new ArchiveRecord.Live(data.PostId, data.PublicId, data.Version, data.Title, data.PostKind, data.PressId, data.PrimaryCategoryId,
                    data.Categories ?? [], data.UnitPath, data.Permalink, data.Languages ?? [], data.PublishedAt, data.UpdatedAt);
                if (!record.Published(live, now)) { Skipped(envelope, data.PostId, data.Version, record); return; }
                var snapshot = ArchiveSnapshot.Take(record, Kind(data.Change), record.Title, data.By, data.UpdatedAt, envelope.Data.GetRawText());
                var body = await ReadAsync(data.PublicId, ct);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    snapshot.Capture(body, now);
                    record.Indexed(PublicVersion.Read(body)); // every language's headline, so the Arabic one is found too
                }
                Stage(record, isNew, snapshot);
                break;
            }
            case ArchivingEvents.PostUnpublished:
            {
                var data = envelope.DataAs<PostUnpublishedData>();
                var (record, isNew) = await RecordAsync(data.PostId, data.PublicId, now, ct);
                var takedown = data.Reason == SnapshotKinds.Takedown;
                var removal = new ArchiveRecord.Removal(data.PostId, data.PublicId, data.Version, takedown, data.PostKind, data.PressId,
                    data.PrimaryCategoryId, data.Categories ?? [], data.UnitPath, data.Permalink, data.Languages ?? [], data.At);
                if (!record.Removed(removal, now)) { Skipped(envelope, data.PostId, data.Version, record); return; }
                Stage(record, isNew, ArchiveSnapshot.Take(record, takedown ? SnapshotKinds.Takedown : SnapshotKinds.Unpublished, record.Title,
                    data.By, data.At, envelope.Data.GetRawText()));
                break;
            }
        }
    }

    private async Task<(ArchiveRecord Record, bool IsNew)> RecordAsync(int postId, string publicId, DateTimeOffset now, CancellationToken ct) =>
        await store.RecordByPostAsync(postId, ct) is { } found ? (found, false) : (ArchiveRecord.Start(postId, publicId, now), true);

    private void Stage(ArchiveRecord record, bool isNew, ArchiveSnapshot snapshot)
    {
        if (isNew) store.Add(record);
        store.Add(snapshot);
    }

    private async Task<string?> ReadAsync(string publicId, CancellationToken ct)
    {
        try { return await content.ReadPublishedAsync(publicId, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Archiving: could not read the public version of {PublicId}; the snapshot keeps the event only.", publicId);
            return null;
        }
    }

    private void Skipped(IntegrationEnvelope envelope, int postId, int version, ArchiveRecord record) =>
        log.LogInformation("Archiving: {Type} for post {PostId} version {Version} is not newer than version {Have}; skipped.",
            envelope.Type, postId, version, record.PostVersion);

    private static string Kind(string change) => change switch
    {
        SnapshotKinds.Published or SnapshotKinds.Republished or SnapshotKinds.Translations or SnapshotKinds.Filing => change,
        _ => SnapshotKinds.Republished
    };
}
