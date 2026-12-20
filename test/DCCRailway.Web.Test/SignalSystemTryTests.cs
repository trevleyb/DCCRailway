using Bunit;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>"Try it": hold a real signal that uses the system at one of its aspects, and let it go.</summary>
[TestFixture]
public class SignalSystemTryTests {
    private BunitContext _ctx = null!;
    private FakeControl? _control;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
        _session = null;
        _control = null;
    }

    private async Task<IRenderedComponent<SignalSystemTry>> RenderAsync(bool unsaved = false, bool used = true, string? aspect = "Stop", bool held = false) {
        var s = FakeControl.SnapshotOf();
        MastConfig[] masts = used ? [new MastConfig("D-end", "three-lamp", []), new MastConfig("other", "demo", [])] : [new MastConfig("other", "demo", [])];
        s = s with {
            Config = s.Config with { SignalSystems = [SignalSystemPageTests.ThreeLamp()], Signals = masts },
            Signals = [.. masts.Select(m => new SignalSnapshot(m.Id, m.System, m.Id == "D-end" ? aspect : null, m.Id == "D-end" && held, true))]
        };
        _control = new FakeControl(s);
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<SignalSystemTry>(p => p.Add(c => c.SystemId, "three-lamp").Add(c => c.Unsaved, unsaved).AddCascadingValue(_session.State!));
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<SignalSystemTry> cut, string text) => cut.FindAll("button").Single(b => b.TextContent.Trim() == text);

    private static void Choose(IRenderedComponent<SignalSystemTry> cut, string label, string value) {
        var l = cut.FindAll("label").Single(x => x.TextContent.Trim() == label);
        cut.Find($"[id='{l.GetAttribute("for")}']").Change(value);
    }

    [Test]
    public async Task Try_it_holds_the_signal_at_the_aspect() {
        var cut = await RenderAsync();
        Choose(cut, "Aspect", "Approach");

        await cut.InvokeAsync(() => Button(cut, "Try it").Click());

        Assert.Multiple(() => {
            Assert.That(_control!.Calls.Single(c => c.Method == "SetSignalAsync").Args, Is.EqualTo(new object?[] { "D-end", "Approach" }));
            Assert.That(cut.Find(".dcc-try-status").TextContent.Trim(), Is.EqualTo("D-end shows Stop"));
        });
    }

    [Test]
    public async Task Its_status_says_when_held() {
        var cut = await RenderAsync(aspect: "Approach", held: true);

        Assert.That(cut.Find(".dcc-try-status").TextContent.Trim(), Is.EqualTo("D-end shows Approach, held"));
    }

    [Test]
    public async Task Let_it_go_releases_it() {
        var cut = await RenderAsync();

        await cut.InvokeAsync(() => Button(cut, "Let it go").Click());

        Assert.That(_control!.Calls.Single(c => c.Method == "ReleaseSignalAsync").Args, Is.EqualTo(new object?[] { "D-end" }));
    }

    [Test]
    public async Task Unsaved_changes_stop_try_it_with_why() {
        var cut = await RenderAsync(unsaved: true);

        Assert.Multiple(() => {
            Assert.That(Button(cut, "Try it").HasAttribute("disabled"), Is.True);
            Assert.That(Button(cut, "Let it go").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find(".dcc-system-try .dcc-form-reason").TextContent.Trim(), Is.EqualTo("Save first: it tries the system as saved."));
        });
    }

    [Test]
    public async Task A_refused_hold_says_why() {
        var cut = await RenderAsync();
        _control!.OnCall = method => method == "SetSignalAsync" ? throw new InvalidOperationException("signal 'D-end' has no aspect 'Approach'") : Task.CompletedTask;

        await cut.InvokeAsync(() => Button(cut, "Try it").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-try-error").TextContent.Trim(), Is.EqualTo("signal 'D-end' has no aspect 'Approach'")));
    }

    [Test]
    public async Task With_the_link_down_it_says_so() {
        var cut = await RenderAsync();

        await _control!.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-system-try .dcc-form-reason").TextContent.Trim(), Is.EqualTo("Not connected to the server")));
    }

    [Test]
    public async Task No_signal_uses_it_says_so() {
        var cut = await RenderAsync(used: false);

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("No signal uses this signal system yet."));
            Assert.That(cut.FindAll("button"), Is.Empty);
        });
    }
}
