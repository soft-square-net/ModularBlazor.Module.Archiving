namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>Module settings (section <c>Archiving</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ArchivingOptions
{
    /// <summary>The largest page a list or search returns.</summary>
    public int MaxPageSize { get; set; } = 100;
}
