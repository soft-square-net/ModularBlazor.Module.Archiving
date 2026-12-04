namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>Module settings (section <c>Archiving</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ArchivingOptions
{
    /// <summary>The largest page a search returns.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// The gateway's address (e.g. <c>http://gateway:5080</c>), through which the archive reads the public version of a
    /// post from Content (<c>/api/content/public/{publicId}</c>, anonymous, with the tenant in <c>X-Tenant</c>). Empty:
    /// snapshots keep Content's event only, and their text stays missing.
    /// </summary>
    public string? ApiBaseUrl { get; set; }
}
