using soft.square.net.ModularBlazor.Abstractions;

// Default settings of this client module: read by the WebApi's client-modules core module when the file is uploaded.
// Open to every signed-in user: what each one may do is decided by the API (archiving.* permissions in the user's
// tenant), and the page shows its answer. The API is tenant-bound, so sign in to a tenant to use it.
[assembly: ClientModule(Name = "Archiving", Layout = "default", RoutePrefixes = new[] { "archiving" },
    Dependencies = new[] { "WebApi.Modules.Archiving.Client" }, Styles = new[] { "archiving.css" },
    NavTitle = "Archive", NavHref = "archiving", NavOrder = 50)]

// The Central pages (Agreements, Collections, Activity) only show data where the archive runs in Central mode.
[assembly: MenuGroup("archiving", "Archive", Icon = "archive", Order = 50)]
[assembly: MenuLink("archive", "Archive", "archiving", Parent = "archiving", Icon = "archive", Order = 10)]
[assembly: MenuLink("agreements", "Agreements", "archiving/agreements", Parent = "archiving", Icon = "handshake", Order = 20)]
[assembly: MenuLink("collections", "Collections", "archiving/collections", Parent = "archiving", Icon = "folders", Order = 30)]
[assembly: MenuLink("activity", "Activity", "archiving/activity", Parent = "archiving", Icon = "history", Order = 40)]
[assembly: MenuLink("retention", "Retention", "archiving/retention", Parent = "archiving", Icon = "shield", Order = 35)]
[assembly: MenuLink("requests", "Access requests", "archiving/requests", Parent = "archiving", Icon = "key", Order = 27)]
[assembly: MenuLink("deposits", "Deposits", "archiving/deposits", Parent = "archiving", Icon = "upload", Order = 25)]
[assembly: MenuLink("restores", "Restores", "archiving/restores", Parent = "archiving", Icon = "history", Order = 36,
    Permissions = new[] { "archiving.central.restore" })]
[assembly: MenuLink("storage-costs", "Storage costs", "archiving/costs", Parent = "archiving", Icon = "shield", Order = 37,
    Permissions = new[] { "archiving.central.restore", "archiving.central.manage" })]
[assembly: MenuLink("curate", "Curate", "archiving/curate", Parent = "archiving", Icon = "auto_fix_high", Order = 35)]

// "Deposit to central archive…" as a file handler of the platform's "open with" registry (IFileHandlers): offered by
// Storage's explorer on any selection of files (Connector mode: the dialog says so where the archive is not one). The platform
// knows three verbs (view, edit, describe); "describe" is the one that neither takes the explorer's Open (view) nor Edit, and it is
// offered while a file is still being scanned. The platform's inspector rejects "*/*" (the handler would be dropped), so the
// type families are listed. Lowest priority: any other Describe handler comes before it.
[assembly: soft.square.net.ModularBlazor.Abstractions.Files.FileHandler("deposit", "Deposit to central archive…", "Module.Archiving/deposit",
    Verb = "describe", MimeTypes = new[] { "image/*", "video/*", "audio/*", "text/*", "application/*" }, Multiple = true, Permissions = new[] { "archiving.deposit" }, Icon = "archive", Priority = -1000)]
