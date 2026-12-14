using Bunit;
using DCCRailway.Client;
using DCCRailway.Web.State;
using Microsoft.Extensions.DependencyInjection;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>Sessions for component tests, over a <see cref="FakeServerHandler"/> and a fake control; retries in a millisecond.</summary>
public static class Sessions {
    public static RailwaySession New(IRailwayControl control, FakeServerHandler server, ITokenStore? tokens = null) =>
        new(FakeServerHandler.Server, tokens ?? new FakeTokenStore(), (_, _, _) => Task.FromResult(control), new HttpClient(server)) {
            RetryInterval = TimeSpan.FromMilliseconds(1),
            TokenCheckInterval = TimeSpan.FromMilliseconds(1)
        };

    /// <summary>
    /// A session already <see cref="SessionStatus.Ready"/> on <paramref name="control"/> (no token needed), added to the context's
    /// services. Started on the renderer's dispatcher, so its state's watchers run there, as in the browser.
    /// </summary>
    public static async Task<RailwaySession> ReadyAsync(BunitContext ctx, IRailwayControl control) {
        var session = New(control, new FakeServerHandler { TokenRequired = false });
        ctx.Services.AddSingleton(session);
        await ctx.Renderer.Dispatcher.InvokeAsync(() => session.StartAsync(CancellationToken.None));
        Assert.That(session.Status, Is.EqualTo(SessionStatus.Ready));
        return session;
    }
}
