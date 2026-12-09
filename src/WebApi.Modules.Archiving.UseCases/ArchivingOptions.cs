namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>The two modes the module runs in (<see cref="ArchivingOptions.Mode"/>).</summary>
public static class ArchivingModes
{
    /// <summary>A publication's archive: its posts' records and snapshots and the deposits it sends to the central archive.</summary>
    public const string Connector = "Connector";

    /// <summary>The central archive of an organization: collections, deposited assets, agreements, activity. Runs in the archive tenant.</summary>
    public const string Central = "Central";
}

/// <summary>Module settings (section <c>Archiving</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ArchivingOptions
{
    /// <summary>The largest page a search returns.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// The gateway's address (e.g. <c>http://gateway:5080</c>), through which the archive reads the public version of a
    /// post from Content (<c>/api/content/public/{publicId}</c>, anonymous, with the tenant in <c>X-Tenant</c>), and, in
    /// Central mode, Storage's and Organization's APIs. Empty: snapshots keep Content's event only, and their text stays
    /// missing; a central archive cannot make folders or import files.
    /// </summary>
    public string? ApiBaseUrl { get; set; }

    /// <summary>
    /// <see cref="ArchivingModes.Connector"/> (default) or <see cref="ArchivingModes.Central"/>. Central is for the one tenant
    /// that is the organization's archive (the Central Unit's tenant): it serves the central endpoints (<c>/api/archiving/central/...</c>);
    /// in every other tenant those answer 404.
    /// </summary>
    public string Mode { get; set; } = ArchivingModes.Connector;


    /// <summary>The identity service the archive's own service client signs in at (client credentials); empty: calls carry the caller's token.</summary>
    public string? ServiceAuthority { get; set; }

    /// <summary>The module's service client (registered in the identity service); the host grants it <c>storage.lifecycle</c>, <c>storage.legal-holds</c> and <c>storage.archive-read</c> in each tenant.</summary>
    public string? ServiceClientId { get; set; }

    public string? ServiceClientSecret { get; set; }

    /// <summary>
    /// Connector mode: the tenant of the organization's central archive (the archive tenant). The connector calls it through the
    /// gateway (<see cref="ApiBaseUrl"/>) with the signed-in user's token; the host must grant this tenant the capabilities in
    /// <c>Tenancy:CrossTenant:Grants</c> (<c>archive.deposit</c>, <c>archive.read</c>). Empty: the publication has no central archive.
    /// </summary>
    public string? CentralTenant { get; set; }

    /// <summary>Connector mode: the most deposits one publish event sends at once (the rest wait and are sent by "Send now").</summary>
    public int MaxDepositsPerEvent { get; set; } = 20;

    /// <summary>Connector mode: the most files one "deposit a folder" gathers.</summary>
    public int MaxFolderFiles { get; set; } = 500;

    /// <summary>How long the agreements (the tenant's links, read from Organization) are kept before they are read again.</summary>
    public int AgreementCacheSeconds { get; set; } = 30;

    /// <summary>
    /// Only for links an older Organization service wrote, which carry no tenant ids: the deployment id the host's tenants are seeded
    /// for (<c>Platform:DeploymentId</c>), so the archive asks the central Organization service which tenant each seed made (its service
    /// client must be in <c>Organization:ServiceClients</c>). Not needed when the links carry tenant ids (Organization preview.3 or newer).
    /// </summary>
    public string? DeploymentId { get; set; }

    /// <summary>A deposit whose import never started (a crash between the two writes) is given up after this many minutes.</summary>
    public int ImportStartGraceMinutes { get; set; } = 15;

    /// <summary>
    /// The archive's own OpenSearch cluster (Central mode), e.g. <c>http://opensearch:9200</c>; a user and password in it become basic
    /// authentication. Empty: no index, the catalogue is searched in SQL (<c>ICentralStore.SearchAssetsAsync</c>). The index is derived data:
    /// the database decides what a caller may see, and a stale or lost index only costs search quality.
    /// </summary>
    public string? OpenSearchUrl { get; set; }

    /// <summary>Keeps environments apart on a shared cluster; the alias is <c>{prefix}-{tenant}-assets</c>.</summary>
    public string SearchIndexPrefix { get; set; } = "mb-archive";

    /// <summary>Files per step of a rebuild of the index.</summary>
    public int SearchReindexBatch { get; set; } = 200;
    /// <summary>Central mode: a purge also needs a workflow's approval (Elsa), recorded by <c>POST /central/purges/{id}/workflow-approval</c>. Off: the owner's and the central unit's approvals are enough.</summary>
    public bool PurgeNeedsWorkflow { get; set; }

    /// <summary>Central mode: the most purge requests one retention sweep raises, and the most approved purges it carries out.</summary>
    public int MaxPurgesPerSweep { get; set; } = 50;

    /// <summary>
    /// How often the background sync runs (minutes; 0 turns it off): in the central archive it applies the agreements' changes (a link's quota),
    /// finishes imports and follows Storage's quota counters; in a publication it sends the deposits that wait and finishes copies (the module's
    /// service client, once the platform issues it a token the centre accepts; until then they wait for "Send now").
    /// </summary>
    public int SyncMinutes { get; set; } = 5;

    /// <summary>How often the retention sweep runs (minutes); 0 turns the background sweep off (the staff can still run it from the Retention page).</summary>
    public int RetentionSweepMinutes { get; set; } = 60;
    /// <summary>
    /// Access requests (D5a): does the central unit decide after the owner? On (default): the owner's yes goes to the central unit, and the
    /// grant starts only after its yes (with Elsa listed for the domain <c>archive</c>, a workflow asks the central approvers). Off: the owner's yes grants.
    /// </summary>
    public bool RequireCentralApproval { get; set; } = true;

    /// <summary>Days of access a request gets when neither the requester nor the owner chose a number.</summary>
    public int DefaultAccessDays { get; set; } = 30;

    /// <summary>The most days of access one request can be granted.</summary>
    public int MaxAccessDays { get; set; } = 365;

    /// <summary>Connector mode: live posts one backfill step looks at (the move of the existing archive to the central archive).</summary>
    public int BackfillPostsPerStep { get; set; } = 10;

    /// <summary>Connector mode: file versions one backfill step sends at most (a step ends after the post that reaches it).</summary>
    public int BackfillFilesPerStep { get; set; } = 50;

    public bool IsCentral => string.Equals(Mode, ArchivingModes.Central, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Is the tenant <paramref name="tenantId"/> the central archive? Yes when <see cref="Mode"/> is Central (a host that serves one archive
    /// tenant), or when the tenant is the one <see cref="CentralTenant"/> names: one host can then run the archive tenant and the
    /// publications side by side with the same settings (a tenant never deposits to itself).
    /// </summary>
    public bool IsCentralFor(string? tenantId) =>
        IsCentral || (!string.IsNullOrWhiteSpace(CentralTenant) && string.Equals(CentralTenant.Trim(), tenantId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The module runs as a publication's connector (the default mode).</summary>
    public bool IsConnector => !IsCentral;
}
