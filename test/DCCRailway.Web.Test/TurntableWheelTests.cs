using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The turntable wheel: its bays as buttons round the pit, the bridge, the words, and turning it.</summary>
[TestFixture]
public class TurntableWheelTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Demo());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    /// <summary>Eight bays 45° apart on connection nce, bay 3 named Roundhouse 3.</summary>
    private static readonly TurntableConfig Tt = new("tt") {
        Name = "Roundhouse turntable", Connection = "nce",
        Bays = Enumerable.Range(1, 8).Select(n => new TurntableBay(n) {
            Name = n == 3 ? "Roundhouse 3" : null, Angle = (n - 1) * 45, Address = 300 + (n + 1) / 2,
            State = n % 2 == 1 ? DCCTurnoutState.Closed : DCCTurnoutState.Thrown
        }).ToList()
    };

    private static RailwaySnapshot Demo(int? at = null, ConnectionState nce = ConnectionState.Connected, TurntableConfig? tt = null) {
        tt ??= Tt;
        var snapshot = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "nce", Plugin = "Simulator" }]);
        return snapshot with {
            Config = snapshot.Config with { Turntables = [tt] },
            Connections = snapshot.Connections.Select(c => c with { State = nce }).ToList(),
            Turntables = [new TurntableSnapshot(tt.Id, at)]
        };
    }

    [Test]
    public async Task Each_bay_is_a_named_button_at_its_angle() {
        var cut = await WheelAsync();

        var bays = cut.FindAll(".dcc-wheel-bay");
        Assert.That(bays.Select(b => b.GetAttribute("aria-label")), Is.EqualTo(Enumerable.Range(1, 8).Select(n => n == 3 ? "Turn to bay 3, Roundhouse 3" : $"Turn to bay {n}")));
        var (x1, y1) = Centre(bays[0]);
        var (x3, y3) = Centre(bays[2]);
        Assert.That((x1, y1 < 50), Is.EqualTo((50.0, true)), "bay 1 is above the centre");
        Assert.That((x3 > 50, Math.Round(y3, 1)), Is.EqualTo((true, 50.0)), "bay 3 is to its right");
    }

    [Test]
    public async Task The_words_say_where_it_is() {
        var cut = await WheelAsync();
        Assert.That(Words(cut), Is.EqualTo("Position not known"));

        _control.State = Demo(at: 3);
        await _control.RaiseAsync(new TurntableChanged("tt", 3));

        cut.WaitForAssertion(() => {
            Assert.That(Words(cut), Is.EqualTo("At bay 3 · Roundhouse 3"));
            Assert.That(Bay(cut, 3).GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(Bay(cut, 1).GetAttribute("aria-pressed"), Is.EqualTo("false"));
        }, Wait);
    }

    [Test]
    public async Task Tapping_a_bay_turns_it() {
        var cut = await WheelAsync();

        await cut.InvokeAsync(() => Bay(cut, 4).Click());

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "TurnTurntableAsync" && Equals(c.Args[0], "tt") && Equals(c.Args[1], 4)), Is.True), Wait);
        Assert.That(Words(cut), Is.EqualTo("Turning to bay 4…"));

        _control.State = Demo(at: 4);
        await _control.RaiseAsync(new TurntableChanged("tt", 4));
        cut.WaitForAssertion(() => Assert.That(Words(cut), Is.EqualTo("At bay 4")), Wait);
    }

    [Test]
    public async Task A_refusal_says_why() {
        _control.OnCall = method => method == "TurnTurntableAsync" ? throw new InvalidOperationException("the command station did not answer") : Task.CompletedTask;
        var cut = await WheelAsync();

        await cut.InvokeAsync(() => Bay(cut, 2).Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-wheel-error").TextContent.Trim(), Is.EqualTo("Not turned: the command station did not answer")), Wait);
        Assert.That(Words(cut), Is.EqualTo("Position not known"));
    }

    [Test]
    public async Task The_link_lost_disables_the_bays_and_says_why() {
        var cut = await WheelAsync();

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));

        cut.WaitForAssertion(() => {
            Assert.That(cut.FindAll(".dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True);
            Assert.That(cut.Find(".dcc-wheel-reason").TextContent.Trim(), Is.EqualTo("Not connected to the server"));
        }, Wait);
    }

    [Test]
    public async Task A_connection_down_says_why() {
        _control.State = Demo(nce: ConnectionState.Faulted);
        var cut = await WheelAsync();

        Assert.That(cut.FindAll(".dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True);
        Assert.That(cut.Find(".dcc-wheel-reason").TextContent.Trim(), Is.EqualTo("Connection nce is not connected"));
    }

    [Test]
    public async Task Bays_close_together_do_not_overlap() {
        var close = Tt with { Bays = [new TurntableBay(1) { Angle = 0, Address = 1 }, new TurntableBay(2) { Angle = 5, Address = 2 }] };
        _control.State = Demo(tt: close);
        var cut = await WheelAsync(close);

        var (x1, y1) = Centre(Bay(cut, 1));
        var (x2, y2) = Centre(Bay(cut, 2));
        // At the widest, 320 px: 1% is 3.2 px; a bay is 44 px across.
        var apart = Math.Sqrt(Math.Pow((x2 - x1) * 3.2, 2) + Math.Pow((y2 - y1) * 3.2, 2));
        Assert.That(apart, Is.GreaterThanOrEqualTo(44), "their centres at least a bay apart");
    }

    [Test]
    public async Task The_preview_sends_nothing() {
        var cut = await WheelAsync(interactive: false);

        Assert.That(cut.FindAll(".dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True);
        Assert.That(cut.FindAll(".dcc-wheel-reason"), Is.Empty, "a preview has nothing to explain");
        Assert.That(_control.Calls.Any(c => c.Method == "TurnTurntableAsync"), Is.False);
    }

    // ---- on the Status board

    [Test]
    public async Task The_status_board_has_a_card_per_turntable() {
        var cut = await StatusAsync();

        cut.WaitForAssertion(() => {
            var card = cut.Find("#dcc-turntables");
            Assert.That(card.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Turntables"));
            Assert.That(card.QuerySelectorAll(".dcc-wheel"), Has.Length.EqualTo(1));
            Assert.That(card.QuerySelector(".dcc-wheel-title")!.TextContent.Trim(), Is.EqualTo("Roundhouse turntable"));
        }, Wait);
    }

    [Test]
    public async Task A_removed_turntable_leaves_the_board() {
        var cut = await StatusAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#dcc-turntables"), Has.Count.EqualTo(1)), Wait);

        var state = Demo();
        _control.State = state with { Config = state.Config with { Turntables = [] }, Turntables = [] };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turntables" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#dcc-turntables"), Is.Empty), Wait);
    }

    // ---- helpers

    private static string Words<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent => cut.Find(".dcc-wheel-words").TextContent.Trim();

    private static IElement Bay<T>(IRenderedComponent<T> cut, int number) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll(".dcc-wheel-bay").Single(b => b.GetAttribute("data-bay") == number.ToString(CultureInfo.InvariantCulture));

    /// <summary>A bay's centre, in percent of the wheel's width (x) and height (y), from its style.</summary>
    private static (double X, double Y) Centre(IElement bay) {
        var style = bay.GetAttribute("style") ?? "";
        double Read(string name) {
            var start = style.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1;
            var end = style.IndexOf('%', start);
            return double.Parse(style[start..end], CultureInfo.InvariantCulture);
        }
        return (Read("left"), Read("top"));
    }

    private async Task<IRenderedComponent<TurntableWheel>> WheelAsync(TurntableConfig? tt = null, bool interactive = true) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<TurntableWheel>(p => {
            p.Add(c => c.Turntable, tt ?? Tt);
            p.Add(c => c.Interactive, interactive);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private async Task<IRenderedComponent<Status>> StatusAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<Status>(p => p.AddCascadingValue(_session!.State!));
    }
}
