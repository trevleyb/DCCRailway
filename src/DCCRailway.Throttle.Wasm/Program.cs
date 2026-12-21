using DCCRailway.Client;
using DCCRailway.Web.State;
using DCCRailway.Throttle.Wasm;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.Logging;
using Radzen;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddRadzenComponents();
// The API is on the server that served the page.
var server = new Uri(builder.HostEnvironment.BaseAddress);
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = server });
builder.Services.AddSingleton<ITokenStore, BrowserTokenStore>();
// The throttles' memory on this device (name, and each throttle's look and last loco), and the clock their heartbeats run on.
builder.Services.AddSingleton<IDeviceStore, BrowserDeviceStore>();
builder.Services.AddSingleton<ThrottlePrefs>();
builder.Services.AddSingleton<StyleChoice>();
builder.Services.AddSingleton(TimeProvider.System);
// The served app's version (app-version.txt, written on publish), so an open tab can tell when the server has a newer app.
builder.Services.AddScoped<IAppVersionSource>(sp => new HttpAppVersionSource(sp.GetRequiredService<HttpClient>()));
// One session for the app: it owns the connection to the railway.
builder.Services.AddSingleton(sp => {
    var clientLogger = sp.GetRequiredService<ILogger<RailwayApiClient>>();
    return new RailwaySession(server, sp.GetRequiredService<ITokenStore>(),
        async (address, token, ct) => await RailwayApiClient.ConnectAsync(address, token, ct, clientLogger, clientName: "throttle app"),
        new HttpClient(),
        sp.GetRequiredService<ILogger<RailwayState>>(),
        sp.GetRequiredService<ILogger<RailwaySession>>());
});

await builder.Build().RunAsync();
