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
}
