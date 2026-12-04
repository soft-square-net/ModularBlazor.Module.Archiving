using soft.square.net.ModularBlazor.Abstractions;

// The Archiving API client as a hidden client module (catalog id "WebApi.Modules.Archiving.Client"): no pages, no menu
// entry; it is loaded when a module that lists it in Dependencies is, and those modules resolve its types from it.
[assembly: ClientModule(Name = "Archiving API client", Hidden = true)]
