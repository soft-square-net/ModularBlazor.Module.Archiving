using soft.square.net.WebApi.Modules.Archiving.Client;

namespace soft.square.net.Module.Archiving;

/// <summary>The Central pages: they only work where the archive runs in Central mode, and say so otherwise.</summary>
public abstract class CentralPageBase : ArchivingPageBase
{
    /// <summary>The mode of the archive (GET /central/status); null until read.</summary>
    protected CentralStatus? Status { get; private set; }

    protected bool NotCentral => Status is { IsCentral: false };

    protected async Task<bool> LoadStatusAsync()
        => await RunAsync(async () => Status = await Api.GetCentralStatusAsync());

    protected static string Size(long? bytes)
    {
        if (bytes is null) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes.Value;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }
}
