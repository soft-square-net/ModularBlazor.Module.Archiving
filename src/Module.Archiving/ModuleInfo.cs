using soft.square.net.ModularBlazor.Abstractions;

// Default settings of this client module: read by the WebApi's client-modules core module when the file is uploaded.
// Open to every signed-in user: what each one may do is decided by the API (archiving.* permissions in the user's
// tenant), and the page shows its answer. The API is tenant-bound, so sign in to a tenant to use it.
[assembly: ClientModule(Name = "Archiving", Layout = "default", RoutePrefixes = new[] { "archiving" },
    Dependencies = new[] { "WebApi.Modules.Archiving.Client" }, Styles = new[] { "archiving.css" },
    NavTitle = "Archiving", NavHref = "archiving", NavOrder = 50)]
