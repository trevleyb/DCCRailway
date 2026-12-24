using AngleSharp.Dom;
using Bunit;
using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>A tap on a panel's turnout or turnout button: the same "changing until the server says" as the Status chip.</summary>
[TestFixture]
public class PanelTurnoutTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Railway([]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void Tapping_the_number_throws_the_turnout() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }));
        cut.Find(".dcc-turnout-number").Click();
        cut.WaitForAssertion(() => Assert.That(_control.Calls.Select(c => (c.Method, c.Args)),
            Is.EqualTo(new[] { ("SetTurnoutAsync", new object?[] { "t1", DCCTurnoutState.Thrown }) })), Wait);
    }

    [Test]
    public void The_marker_sits_on_the_points_and_says_the_number() {
        var marker = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" })).Find(".dcc-turnout-number");
        var rect = marker.QuerySelector("rect")!;
        var text = marker.QuerySelector("text")!;
        Assert.Multiple(() => {
            Assert.That((rect.GetAttribute("x"), rect.GetAttribute("y"), rect.GetAttribute("width"), rect.GetAttribute("height"), rect.GetAttribute("rx")),
                Is.EqualTo(("59", "59", "26", "26", "13")), "on the points at (72, 72), the concept's 26 ring");
            Assert.That((rect.GetAttribute("fill"), rect.GetAttribute("stroke"), rect.GetAttribute("stroke-width")),
                Is.EqualTo(("var(--dcc-panel)", "var(--dcc-track-soft)", "2")), "closed: a white ring edged in the soft track colour");
            Assert.That(rect.HasAttribute("stroke-dasharray"), Is.False);
            Assert.That((text.TextContent, text.GetAttribute("fill"), text.GetAttribute("font-weight"), text.GetAttribute("font-size")),
                Is.EqualTo(("t1", "var(--dcc-text)", "700", "13")));
        });
    }

    [Test]
    public void A_turnout_not_known_has_a_dashed_marker() {
        SetPosition("t1", DCCTurnoutState.Unknown);
        var marker = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" })).Find(".dcc-turnout-number");
        var rect = marker.QuerySelector("rect")!;
        Assert.Multiple(() => {
            Assert.That((rect.GetAttribute("fill"), rect.GetAttribute("stroke"), rect.GetAttribute("stroke-dasharray")),
                Is.EqualTo(("var(--dcc-panel)", "#7A8697", "3 3")));
            Assert.That(marker.QuerySelector("text")!.GetAttribute("fill"), Is.EqualTo("var(--dcc-text)"));
        });
    }

    [Test]
    public void Tapping_a_three_ways_second_marker_throws_its_second_turnout() {
        var cut = Render(Panel("p", new PieceConfig("three-way", 1, 1) { Turnout = "t1", Turnout2 = "t2" }));
        var markers = cut.FindAll(".dcc-turnout-number");
        Assert.Multiple(() => {
            Assert.That(markers.Select(m => m.GetAttribute("data-slot")), Is.EqualTo(new[] { "first", "second" }));
            Assert.That(Piece(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, closed; turnout t2, thrown"));
        });

        cut.Find(".dcc-panel-second").Click();

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Select(c => (c.Method, c.Args)),
            Is.EqualTo(new[] { ("SetTurnoutAsync", new object?[] { "t2", DCCTurnoutState.Closed }) }), "the second only, back to closed"), Wait);
    }

    [Test]
    public async Task Tapping_a_closed_turnout_piece_throws_it_and_shows_changing_until_the_event() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }));
        Assert.Multiple(() => {
            Assert.That(Piece(cut).GetAttribute("role"), Is.EqualTo("button"));
            Assert.That(Piece(cut).GetAttribute("tabindex"), Is.EqualTo("0"));
            Assert.That(Piece(cut).QuerySelector(".dcc-panel-hit")!.GetAttribute("r"), Is.EqualTo("28"));
        });

        Piece(cut).Click();

        Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("SetTurnoutAsync", new object?[] { "t1", DCCTurnoutState.Thrown }) }));
        Assert.Multiple(() => {
            Assert.That(Piece(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, changing"));
            Assert.That(Piece(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(Piece(cut).QuerySelector(".dcc-panel-changing"), Is.Not.Null);
        });

        SetPosition("t1", DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(Piece(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, thrown"));
            Assert.That(Piece(cut).HasAttribute("aria-disabled"), Is.False);
        }), Wait);
    }

    [Test]
    public void A_second_tap_while_changing_sends_nothing() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }));

        Piece(cut).Click();
        Piece(cut).Click();

        Assert.That(_control.Calls, Has.Count.EqualTo(1));
    }

    [TestCase("Enter")]
    [TestCase(" ")]
    public void Enter_and_space_tap_too(string key) {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t2" }));

        Piece(cut).KeyDown(new KeyboardEventArgs { Key = key });

        Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "t2", DCCTurnoutState.Closed }));
    }

    [Test]
    public async Task A_tap_while_the_link_is_down_sends_nothing() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }, new PieceConfig("three-way", 0, 0) { Turnout = "t1", Turnout2 = "t2" }));

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        cut.WaitForAssertion(() => Assert.That(Piece(cut, 0).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, not known")), Wait);

        Piece(cut, 0).Click();
        cut.Find("[data-piece='1'] .dcc-panel-second").Click();

        Assert.Multiple(() => {
            Assert.That(_control.Calls, Is.Empty);
            Assert.That(Piece(cut, 0).GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(Piece(cut, 1).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, not known; turnout t2, not known"));
            Assert.That(Piece(cut, 1).GetAttribute("aria-disabled"), Is.EqualTo("true"));
        });
    }

    [Test]
    public async Task A_piece_whose_turnout_is_removed_shows_not_known_and_sends_nothing() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }));

        _control.State = _control.State with {
            Config = _control.State.Config with { Turnouts = [.. _control.State.Config.Turnouts.Where(t => t.Id != "t1")] },
            Turnouts = [.. _control.State.Turnouts.Where(t => t.Id != "t1")]
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.That(Piece(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, not known")), Wait);
        Piece(cut).Click();
        Assert.Multiple(() => {
            Assert.That(_control.Calls, Is.Empty);
            Assert.That(Piece(cut).GetAttribute("aria-disabled"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void A_piece_that_names_no_turnout_is_not_a_button() {
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1), new PieceConfig("turnout-button", 0, 0)));

        Assert.That(cut.FindAll("[role='button']"), Is.Empty);
    }

    [Test]
    public void A_failed_call_is_a_notification_and_the_piece_returns_to_the_reported_state() {
        _control.OnCall = _ => throw new InvalidOperationException("no answer");
        var cut = Render(Panel("p", new PieceConfig("turnout-left", 1, 1) { Turnout = "t1" }));

        Piece(cut).Click();

        cut.WaitForAssertion(() => Assert.That(Piece(cut).GetAttribute("aria-label"), Is.EqualTo("Turnout t1, closed")), Wait);
        var message = _ctx.Services.GetRequiredService<NotificationService>().Messages.Single();
        Assert.Multiple(() => {
            Assert.That(message.Severity, Is.EqualTo(NotificationSeverity.Error));
            Assert.That(message.Summary, Is.EqualTo("Turnout t1"));
            Assert.That(message.Detail, Is.EqualTo("no answer"));
        });
    }

    private void SetPosition(string id, DCCTurnoutState position) =>
        _control.State = _control.State with {
            Turnouts = _control.State.Turnouts.Select(t => t.Id == id ? t with { Position = position, Commanded = position } : t).ToList()
        };

    private IRenderedComponent<PanelView> Render(DCCRailway.Service.Config.PanelConfig panel) =>
        _ctx.Render<PanelView>(p => p.Add(c => c.Panel, panel).AddCascadingValue(_session.State!));

    private static IElement Piece(IRenderedComponent<PanelView> cut, int index = 0) => cut.Find($"[data-piece='{index}']");
}
