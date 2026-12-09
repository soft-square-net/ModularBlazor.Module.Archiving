namespace soft.square.net.Module.Archiving.Dialogs;

/// <summary>The dialogs this module provides to every module (IModuleDialogs): the id and the JSON shapes are the contract.</summary>
public static class ArchivingDialogs
{
    /// <summary>
    /// Deposit files in the Central archive. Parameters <c>{ ids: [file ids] }</c> (Storage's explorer sends these), or
    /// <c>{ file: { id } }</c> / <c>{ files: [{ id }] }</c>. Result <c>{ sent, waiting, refused }</c>; cancelled when nothing was sent.
    /// It is a file handler ("Deposit to central archive…") of the "open with" registry.
    /// </summary>
    public const string Deposit = "Module.Archiving/deposit";

    /// <summary>
    /// Why an original is needed: the Explorer's "Request access…" on a file of the Central archive place asks it. Parameters
    /// <c>{ name?, count? }</c> (the file and how many are selected); result <c>{ reason, days? }</c>, which the place's command sends to
    /// the request endpoint. It also provides <c>storage:place</c>: Storage's explorer reads that from this module's metadata to show the
    /// "Central archive" place (answered by <c>/api/archiving/explorer</c>); the dialog itself is only opened by that command.
    /// </summary>
    public const string RequestAccess = "Module.Archiving/request-access";
}
