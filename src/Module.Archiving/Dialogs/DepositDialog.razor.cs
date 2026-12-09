using Microsoft.AspNetCore.Components;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.WebApi.Modules.Archiving.Client;

namespace soft.square.net.Module.Archiving.Dialogs;

public partial class DepositDialog
{
    [CascadingParameter] public IDialogReference Dialog { get; set; } = default!;

    /// <summary>The caller's parameters (web JSON): ids, or file / files objects carrying an id.</summary>
    internal sealed record Parameters(List<string>? Ids, FileRefJson? File, List<FileRefJson>? Files);

    internal sealed record FileRefJson(string? Id);

    private bool _loading = true;
    private ConnectorStatus? _status;
    private List<Guid> _ids = [];
    private IReadOnlyList<FileDepositStatus> _states = [];
    private string _licence = "";
    private string _visibility = "";
    private string _tenants = "";
    private bool _originalsOpen;

    private bool CanDeposit => _status is { IsConnector: true, CanDeposit: true } && _ids.Count > 0;

    /// <summary>The file ids a caller asked for, in any of the shapes the contract allows; duplicates and non-ids dropped.</summary>
    internal static List<Guid> IdsOf(Parameters? p)
    {
        var all = (p?.Ids ?? []).Concat((p?.Files ?? []).Select(f => f.Id)).Append(p?.File?.Id);
        return [.. all.Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct()];
    }

    protected override async Task OnInitializedAsync()
    {
        _ids = IdsOf(Dialog.GetParameters<Parameters>());
        await RunAsync(async () =>
        {
            _status = await Api.GetConnectorStatusAsync();
            if (_status.IsConnector && _ids.Count > 0)
                _states = await Api.GetDepositStatusAsync(new DepositStatusRequest { FileIds = _ids });
        }, toast: false);
        _loading = false;
    }

    private FileDepositStatus? StatusOf(Guid id) => _states.FirstOrDefault(s => s.FileId == id.ToString());

    internal DepositFilesRequest BuildRequest() => new()
    {
        Files = [.. _ids.Select(id => new DepositFileRef { FileId = id })],
        Licence = string.IsNullOrWhiteSpace(_licence) ? null : _licence.Trim(),
        Visibility = string.IsNullOrEmpty(_visibility) ? null : _visibility,
        AllowedTenants = _visibility == "publications"
            ? [.. _tenants.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
            : null,
        OriginalsOpen = _originalsOpen ? true : null,
    };

    private async Task DepositAsync()
    {
        DepositFilesResult? result = null;
        var ok = await RunAsync(async () => result = await Api.DepositFilesAsync(BuildRequest()));
        if (!ok || result is null) return;
        await MudTail.ToastAsync(L["Deposit: {0} sent, {1} waiting, {2} refused.", result.Sent, result.Waiting, result.Refused],
            result.Refused > 0 ? "warning" : "success");
        Dialog.Close(new { sent = result.Sent, waiting = result.Waiting, refused = result.Refused });
    }
}
