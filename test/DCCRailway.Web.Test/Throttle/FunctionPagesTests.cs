using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle;
using Microsoft.AspNetCore.Components.Web;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R7b (§1c): one page of 8 keys at a time, ‹ › and a swipe to turn, the dots saying where.</summary>
[TestFixture]
public class FunctionPagesTests {
    private BunitContext _ctx = null!;

    private static LocoConfig Loco(string id = "gp9", int last = 20) => new(id, 3, null) {
        Functions = [..Enumerable.Range(0, last + 1).Select(n => n == 2 ? new LocoFunction(2, "Horn", true) : new LocoFunction(n, $"Key {n}"))]
    };

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    private IRenderedComponent<FunctionPages> Render(LocoConfig loco) =>
        _ctx.Render<FunctionPages>(p => p.Add(c => c.Config, loco).Add(c => c.Enabled, true).Add(c => c.Set, (_, _) => Task.CompletedTask));

    private static string Title(IRenderedComponent<FunctionPages> cut) => cut.Find(".dcc-fpage-title").TextContent.Trim();

    private static int Dot(IRenderedComponent<FunctionPages> cut) =>
        cut.FindAll(".dcc-dots i").Select((d, i) => (d, i)).Single(x => x.d.ClassList.Contains("on")).i;

    [Test]
    public void A_loco_with_one_page_of_keys_shows_no_empty_slots() {
        var cut = Render(Loco(last: 2));
        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-fn--empty"), Is.Empty, "R11: three keys are three buttons, not three and five dashed boxes");
            Assert.That(cut.FindAll(".dcc-fgrid2 .dcc-fn"), Has.Count.EqualTo(3));
        });
    }

    [Test]
    public void It_shows_eight_slots_and_the_first_title() {
        var cut = Render(Loco());

        Assert.Multiple(() => {
            Assert.That(Title(cut), Is.EqualTo("F0–F7"));
            Assert.That(cut.FindAll(".dcc-fgrid2 .dcc-fn"), Has.Count.EqualTo(8));
            Assert.That(cut.FindAll(".dcc-dots i"), Has.Count.EqualTo(3));
            Assert.That(cut.Find("button[aria-label='Previous functions']").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void Next_and_previous_turn_and_the_dot_moves() {
        var cut = Render(Loco());

        cut.Find("button[aria-label='Next functions']").Click();
        Assert.That((Title(cut), Dot(cut)), Is.EqualTo(("F8–F15", 1)));
        cut.Find("button[aria-label='Next functions']").Click();
        Assert.That((Title(cut), Dot(cut)), Is.EqualTo(("F16–F20", 2)));
        Assert.That(cut.Find("button[aria-label='Next functions']").HasAttribute("disabled"), Is.True);
        Assert.That(cut.FindAll(".dcc-fn--empty"), Has.Count.EqualTo(3), "the slots past F20 are empty, not buttons");

        cut.Find("button[aria-label='Previous functions']").Click();
        Assert.That(Title(cut), Is.EqualTo("F8–F15"));
    }

    [Test]
    public void A_swipe_left_turns_to_the_next_page_and_right_back() {
        var cut = Render(Loco());
        var keys = cut.Find(".dcc-fpage-keys");

        keys.PointerDown(new PointerEventArgs { ClientX = 200, ClientY = 10 });
        cut.Find(".dcc-fpage-keys").PointerUp(new PointerEventArgs { ClientX = 140, ClientY = 12 });
        Assert.That(Title(cut), Is.EqualTo("F8–F15"));

        cut.Find(".dcc-fpage-keys").PointerDown(new PointerEventArgs { ClientX = 100, ClientY = 10 });
        cut.Find(".dcc-fpage-keys").PointerUp(new PointerEventArgs { ClientX = 170, ClientY = 10 });
        Assert.That(Title(cut), Is.EqualTo("F0–F7"));
    }

    [Test]
    public void A_short_move_is_a_tap_not_a_swipe() {
        var cut = Render(Loco());

        cut.Find(".dcc-fpage-keys").PointerDown(new PointerEventArgs { ClientX = 200, ClientY = 10 });
        cut.Find(".dcc-fpage-keys").PointerUp(new PointerEventArgs { ClientX = 180, ClientY = 10 });

        Assert.That(Title(cut), Is.EqualTo("F0–F7"));
    }

    [Test]
    public void A_new_loco_starts_on_its_first_page() {
        var cut = Render(Loco());
        cut.Find("button[aria-label='Next functions']").Click();
        cut.Find("button[aria-label='Next functions']").Click();

        cut.Render(p => p.Add(c => c.Config, Loco("other", 9)));

        Assert.That(Title(cut), Is.EqualTo("F0–F7"));
    }

    [Test]
    public void A_key_shows_its_number_its_name_with_a_title_and_hold() {
        var cut = Render(Loco());
        var horn = cut.FindAll("button.dcc-fn")[2];

        Assert.Multiple(() => {
            Assert.That(horn.QuerySelector(".dcc-fn-num")!.TextContent.Trim(), Is.EqualTo("F2"));
            Assert.That(horn.QuerySelector(".dcc-fn-label")!.TextContent.Trim(), Is.EqualTo("Horn"));
            Assert.That(horn.GetAttribute("title"), Is.EqualTo("F2 Horn"));
            Assert.That(horn.QuerySelector(".dcc-fn-hold")!.TextContent.Trim(), Is.EqualTo("HOLD"));
            Assert.That(cut.FindAll("button.dcc-fn")[1].QuerySelector(".dcc-fn-hold"), Is.Null);
        });
    }
}
