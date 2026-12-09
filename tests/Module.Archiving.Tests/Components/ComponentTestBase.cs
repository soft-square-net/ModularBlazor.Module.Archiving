using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions.MudTail;

namespace soft.square.net.Module.Archiving.Tests.Components;

public abstract class ComponentTestBase : BunitContext
{
    internal FakeGateway Gateway { get; } = new();

    protected ComponentTestBase()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpClients(new HttpClient(Gateway) { BaseAddress = new Uri("http://gateway.test/") }));
        Services.AddSingleton<IStringLocalizerFactory, KeyLocalizerFactory>();
        Services.AddScoped<MudTailRuntime>();
    }

    protected const string ConnectorOn = """{"mode":"Connector","isConnector":true,"configured":true,"centralTenant":"central","serviceClientConfigured":false,"pending":1,"sent":0,"stored":2,"refused":0,"flaggedCopies":1,"canDeposit":true,"canBrowse":true,"canDownload":true,"canManage":true}""";
}
