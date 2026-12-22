using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Decoders;
using DCCRailway.Web.Test.Fakes;

namespace DCCRailway.Web.Test.Decoders;

/// <summary>"Try it": drive the loco from the Decoder settings page, in a throttle session of its own, on the layout only.</summary>
[TestFixture]
public class TryItStripTests : DecoderPageFixture {
    private static readonly LocoConfig Gp9 = new("gp9", 3204, "sim", true) { Name = "GP9" };

    private async Task<IRenderedComponent<TryItStrip>> StripAsync(bool enabled) {
        var session = await SessionAsync();
        return Ctx.Render<TryItStrip>(p => {
            p.Add(c => c.Loco, Gp9);
            p.Add(c => c.Enabled, enabled);
            p.AddCascadingValue(session.State!);
        });
    }

    private List<(string Method, object?[] Args)> CallsTo(string method) => Control.Calls.Where(c => c.Method == method).ToList();

    private static async Task TryAsync(IRenderedComponent<TryItStrip> cut) {
        await cut.Find("button.dcc-try-take").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("input.dcc-try-speed"), Is.Not.Empty), Wait);
    }

    [Test]
    public async Task On_the_programming_track_it_only_says_where() {
        var cut = await StripAsync(enabled: false);

        Assert.That(cut.Find(".dcc-try-strip").TextContent.Trim(), Does.EndWith("Put the loco on the layout to try it"));
        Assert.That(cut.FindAll("button"), Is.Empty);
    }

    [Test]
    public async Task Try_it_takes_the_loco_in_its_own_session() {
        var cut = await StripAsync(enabled: true);

        await TryAsync(cut);

        Assert.That(CallsTo(nameof(FakeControl.OpenThrottleAsync)).Single().Args, Is.EqualTo(new object?[] { "Decoder settings" }));
        Assert.That(CallsTo(nameof(FakeControl.TakeLocoAsync)).Single().Args[1], Is.EqualTo("gp9"));
    }

    [Test]
    public async Task The_slider_sets_the_speed() {
        var cut = await StripAsync(enabled: true);
        await TryAsync(cut);

        cut.Find("input.dcc-try-speed").Change("40");
        cut.WaitForAssertion(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleSpeedAsync)), Has.Count.EqualTo(1)), Wait);
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Reverse").Click();
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Stop").Click();

        cut.WaitForAssertion(() => Assert.That(CallsTo(nameof(FakeControl.ThrottleStopAsync)), Has.Count.EqualTo(1)), Wait);
        var speeds = CallsTo(nameof(FakeControl.ThrottleSpeedAsync)).Select(c => (c.Args[2], c.Args[3])).ToList();
        Assert.That(speeds, Is.EqualTo(new[] { ((object?)40, (object?)"fwd"), (40, "rev") }));
    }

    [Test]
    public async Task Let_go_releases_the_loco() {
        var cut = await StripAsync(enabled: true);
        await TryAsync(cut);

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Let go").Click();

        cut.WaitForAssertion(() => Assert.That(CallsTo(nameof(FakeControl.ReleaseLocoAsync)), Has.Count.EqualTo(1)), Wait);
        // The call is recorded before the strip draws again: wait for the Try button, not just the call.
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button.dcc-try-take"), Has.Count.EqualTo(1)), Wait);
    }

    [Test]
    public async Task Leaving_lets_the_loco_go() {
        var cut = await StripAsync(enabled: true);
        await TryAsync(cut);

        await cut.Instance.DisposeAsync();

        Assert.That(CallsTo(nameof(FakeControl.EndThrottleAsync)), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Choosing_the_programming_track_ends_the_session() {
        var cut = await StripAsync(enabled: true);
        await TryAsync(cut);

        cut.Render(p => p.Add(c => c.Enabled, false));

        cut.WaitForAssertion(() => Assert.That(CallsTo(nameof(FakeControl.EndThrottleAsync)), Has.Count.EqualTo(1)), Wait);
        Assert.That(cut.FindAll("input.dcc-try-speed"), Is.Empty);
    }

    [Test]
    public async Task A_refused_take_says_why() {
        Control.OnThrottle = (method, _) => method == nameof(FakeControl.TakeLocoAsync)
            ? throw new InvalidOperationException("gp9 is held by another throttle") : Task.CompletedTask;
        var cut = await StripAsync(enabled: true);

        await cut.Find("button.dcc-try-take").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-try-strip .dcc-error").TextContent.Trim(), Is.EqualTo("gp9 is held by another throttle")), Wait);
        Assert.That(cut.FindAll("input.dcc-try-speed"), Is.Empty);
    }
}
