using DCCRailway.Client;
using DCCRailway.Controller.DccEx.Web;
using DCCRailway.Controller.Digitrax.Web;
using DCCRailway.Controller.Esu.Web;
using DCCRailway.Controller.Lenz.Web;
using DCCRailway.Controller.Marklin.Web;
using DCCRailway.Controller.NCE.Web;
using DCCRailway.Controller.Virtual.Web;
using DCCRailway.Web.Plugins;
using DCCRailway.Web.State;
using DCCRailway.Web.Wasm;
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
builder.Services.AddSingleton<DieselSetups>();
builder.Services.AddSingleton<StyleChoice>();
// Sounds on this device: whether they play (Settings › Appearance), and the browser's audio.
builder.Services.AddSingleton<SoundPrefs>();
builder.Services.AddSingleton<ISoundPlayer, BrowserSoundPlayer>();
builder.Services.AddSingleton(TimeProvider.System);
// Each kind of command station's own connection screen; one without gets the generic fields.
builder.Services.AddSingleton(new ConnectionScreens().Add(NceScreens.Screen).Add(NceScreens.Analyser).Add(SimulatorScreens.Screen)
    .Add(DccExScreens.Screen).Add(DigitraxScreens.Screen).Add(LenzScreens.Screen).Add(EsuScreens.Screen).Add(MarklinScreens.Screen));
// The served app's version (app-version.txt, written on publish), so an open tab can tell when the server has a newer app.
builder.Services.AddScoped<IAppVersionSource>(sp => new HttpAppVersionSource(sp.GetRequiredService<HttpClient>()));
// One session for the app: it owns the connection to the railway.
builder.Services.AddSingleton(sp => {
    var clientLogger = sp.GetRequiredService<ILogger<RailwayApiClient>>();
    return new RailwaySession(server, sp.GetRequiredService<ITokenStore>(),
        async (address, token, ct) => await RailwayApiClient.ConnectAsync(address, token, ct, clientLogger, clientName: "web app"),
        new HttpClient(),
        sp.GetRequiredService<ILogger<RailwayState>>(),
        sp.GetRequiredService<ILogger<RailwaySession>>());
});

await builder.Build().RunAsync();
