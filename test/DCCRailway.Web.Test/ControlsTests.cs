using Bunit;
using DCCRailway.Web.Components;
using Microsoft.AspNetCore.Components.Web;

namespace DCCRailway.Web.Test;

/// <summary>The Status board's shared controls: the area filter, the search box and the confirm bar.</summary>
[TestFixture]
public class ControlsTests {
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    // ---- area filter

    [Test]
    public void Area_filter_offers_all_then_each_area_and_marks_the_selected_one() {
        var cut = _ctx.Render<AreaFilter>(p => p.Add(c => c.Areas, ["Main line", "Yard"]).Add(c => c.Selected, "Yard"));

        var buttons = cut.FindAll("button");
        Assert.Multiple(() => {
            Assert.That(cut.Find("[role=group]").GetAttribute("aria-label"), Is.EqualTo("Area"));
            Assert.That(buttons.Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "All", "Main line", "Yard" }));
            Assert.That(buttons.Select(b => b.GetAttribute("aria-pressed")), Is.EqualTo(new[] { "false", "false", "true" }));
        });
    }

    [Test]
    public void Area_filter_with_nothing_selected_marks_all() {
        var cut = _ctx.Render<AreaFilter>(p => p.Add(c => c.Areas, ["Yard"]).Add(c => c.Selected, null));

        Assert.That(cut.FindAll("button").Select(b => b.GetAttribute("aria-pressed")), Is.EqualTo(new[] { "true", "false" }));
    }

    [Test]
    public void Area_filter_says_which_area_was_picked_and_all_is_null() {
        List<string?> picked = [];
        var cut = _ctx.Render<AreaFilter>(p => p.Add(c => c.Areas, ["Main line", "Yard"]).Add(c => c.Selected, null)
                                               .Add(c => c.SelectedChanged, (string? a) => picked.Add(a)));

        cut.FindAll("button")[1].Click();
        cut.FindAll("button")[0].Click();

        Assert.That(picked, Is.EqualTo(new string?[] { "Main line", null }));
    }

    // ---- search box

    [Test]
    public void Search_box_is_labelled_search_and_reports_each_keystroke() {
        List<string?> typed = [];
        var cut = _ctx.Render<SearchBox>(p => p.Add(c => c.Value, "we").Add(c => c.ValueChanged, (string? v) => typed.Add(v)));

        var input = cut.Find("input");
        Assert.Multiple(() => {
            Assert.That(cut.Find($"label[for='{input.Id}']").TextContent.Trim(), Is.EqualTo("Search"));
            Assert.That(input.GetAttribute("type"), Is.EqualTo("search"));
            Assert.That(input.GetAttribute("value"), Is.EqualTo("we"));
        });

        input.Input("wes");
        input.Input("west");

        Assert.That(typed, Is.EqualTo(new[] { "wes", "west" }));
    }

    // ---- confirm bar

    [Test]
    public void Confirm_bar_asks_its_question_with_two_buttons() {
        var confirmed = 0;
        var cut = RenderConfirm(() => confirmed++, () => { });

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-confirm-question").TextContent.Trim(), Is.EqualTo("Move all 3 turnouts?"));
            Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Reset turnouts", "Cancel" }));
        });

        cut.FindAll("button")[0].Click();
        Assert.That(confirmed, Is.EqualTo(1));
    }

    [Test]
    public void Confirm_bar_cancels_on_escape_and_on_cancel() {
        var cancelled = 0;
        var confirmed = 0;
        var cut = RenderConfirm(() => confirmed++, () => cancelled++);

        cut.Find(".dcc-confirm-bar").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.Find(".dcc-confirm-bar").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        cut.FindAll("button")[1].Click();

        Assert.Multiple(() => {
            Assert.That(cancelled, Is.EqualTo(2), "Escape and Cancel cancel; another key does nothing");
            Assert.That(confirmed, Is.Zero);
        });
    }

    [Test]
    public void Confirm_bar_puts_the_focus_on_its_confirm_button_when_it_opens() {
        var cut = RenderConfirm(() => { }, () => { });

        _ctx.JSInterop.VerifyFocusAsyncInvoke().Arguments[0].ShouldBeElementReferenceTo(cut.Find("button.dcc-confirm-yes"));
    }

    private IRenderedComponent<ConfirmBar> RenderConfirm(Action confirm, Action cancel) =>
        _ctx.Render<ConfirmBar>(p => p.Add(c => c.Question, "Move all 3 turnouts?").Add(c => c.ConfirmText, "Reset turnouts")
                                      .Add(c => c.OnConfirm, confirm).Add(c => c.OnCancel, cancel));
}
