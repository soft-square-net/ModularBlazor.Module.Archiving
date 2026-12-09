using Microsoft.AspNetCore.Components;
using soft.square.net.ModularBlazor.Abstractions;

namespace soft.square.net.Module.Archiving.Dialogs;

public partial class RequestAccessDialog
{
    [CascadingParameter] public IDialogReference Dialog { get; set; } = default!;

    internal sealed record Parameters(string? Name, int? Count);

    private string? _name;
    private int _count = 1;
    private string _reason = "";
    private int? _days;

    private bool CanSend => !string.IsNullOrWhiteSpace(_reason);

    protected override void OnInitialized()
    {
        var p = Dialog.GetParameters<Parameters>();
        _name = p?.Name;
        _count = Math.Max(1, p?.Count ?? 1);
    }

    private void Send()
    {
        if (!CanSend) return;
        Dialog.Close(new { reason = _reason.Trim(), days = _days is > 0 ? _days : null });
    }
}
