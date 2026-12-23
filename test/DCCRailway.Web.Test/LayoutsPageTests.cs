using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The Layouts page: the server's layouts, switching to another (asking first), and making a new one.</summary>
[TestFixture]
public class LayoutsPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private const string Confirm =
        "Switching stops every train and loads 'Branch line'. Track power stays as it is. Turnouts move only as 'Branch line' sets them at start.";

    private static readonly DateTimeOffset Saved = new(2026, 12, 1, 14, 5, 0, TimeSpan.Zero);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl {
            LayoutList = new LayoutsReply(true, "main", [
                new LayoutInfo("main", "Main line", Saved, true, null, true) { Plugins = ["Simulator", "Simulator", "NCEPowerCab"], Aius = 1 },
                new LayoutInfo("branch", "Branch line", null, true, null, false),
                new LayoutInfo("broken", null, Saved, false, "turnout t9: connection 'x' does not exist", false) {
                    Problems = ["turnout t9: connection 'x' does not exist", "signal 7 has no rule book"], Plugins = ["NCEPowerCab"]
                }
            ]) { Root = "/srv/layouts" }
        };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test] // R4b (prototype §4b)
    public async Task The_table_reads_like_the_prototype() {
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("table.dcc-list[data-kind=layouts] thead th")
                    .Select(t => t.QuerySelector(".dcc-visually-hidden") is null ? t.TextContent.Trim() : ""),
                Is.EqualTo(new[] { "Name", "Folder", "Last saved", "Connections", "Check", "" }), "the last is named for screen readers only");
            var main = Cells(Row(cut, "main"));
            Assert.That(main[0], Is.EqualTo("Main line"));
            Assert.That(main[1], Is.EqualTo("main/"));
            Assert.That(main[3], Is.EqualTo("2 simulators, NCE Power Cab, 1 AIU"));
            Assert.That(main[4], Is.EqualTo("Passes the check"));
            Assert.That(Row(cut, "main").QuerySelector("td:nth-child(5) .dcc-lampdot")!.ClassList, Does.Contain("dcc-lampdot--on"));
            Assert.That(main[5], Is.EqualTo("Loaded"));
            Assert.That(Row(cut, "main").QuerySelectorAll("button"), Is.Empty);
            Assert.That(Cells(Row(cut, "branch"))[2], Is.EqualTo("Never"));
            Assert.That(Cells(Row(cut, "branch"))[3], Is.EqualTo("—"), "no connections");
            Assert.That(ButtonIn(Row(cut, "branch"), "Switch").GetAttribute("aria-label"), Is.EqualTo("Switch to Branch line"));
        });
    }

    [Test]
    public async Task A_layout_with_problems_shows_them_and_cannot_be_switched_to() {
        var cut = await RenderAsync();
        var broken = Row(cut, "broken");
        Assert.Multiple(() => {
            Assert.That(Cells(broken)[4], Is.EqualTo("2 problems"));
            Assert.That(broken.QuerySelector("td:nth-child(5) .dcc-lampdot")!.ClassList, Does.Contain("dcc-lampdot--off"));
            Assert.That(broken.QuerySelectorAll("button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "See problems" }));
        });

        ButtonIn(broken, "See problems").Click();

        Assert.That(cut.FindAll("tr.dcc-layout-problems li").Select(l => l.TextContent.Trim()),
            Is.EqualTo(new[] { "turnout t9: connection 'x' does not exist", "signal 7 has no rule book" }));
        Assert.That(ButtonIn(Row(cut, "broken"), "Hide problems").GetAttribute("aria-expanded"), Is.EqualTo("true"));
    }

    [Test]
    public async Task The_foot_says_how_many_and_where_and_each_problem() {
        var cut = await RenderAsync();
        Assert.That(cut.Find("p.dcc-list-foot").TextContent.Trim(),
            Is.EqualTo("3 layouts in /srv/layouts. broken: turnout t9: connection 'x' does not exist; signal 7 has no rule book."));
    }

    [Test]
    public async Task Copy_a_layout_and_New_layout_are_in_the_title_and_open_the_form() {
        var cut = await RenderAsync();
        Assert.That(cut.FindAll(".dcc-ptitle button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Copy a layout", "+ New layout" }));
        Assert.That(cut.FindAll("label").Select(l => l.TextContent.Trim()), Does.Not.Contain("Folder name"), "closed until asked");

        Button(cut, "Copy a layout").Click();

        Assert.That(Field(cut, "Start from").GetAttribute("value"), Is.EqualTo("main"), "a copy of the loaded one");
    }

    [TestCase(0, 0, 10, 12, "10:12 today")]
    [TestCase(-3, 0, 9, 0, "Monday 21 Dec")]
    [TestCase(-22, 0, 9, 0, "2 Dec")]
    [TestCase(-400, 0, 9, 0, "19 Nov 2025")]
    public void Last_saved_reads_like_the_prototype(int days, int _, int hour, int minute, string expected) {
        var now = new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
        var saved = new DateTimeOffset(2026, 12, 24, hour, minute, 0, TimeSpan.Zero).AddDays(days);
        Assert.That(Layouts.SavedText(saved, now, TimeZoneInfo.Utc), Is.EqualTo(expected));
    }

    [Test]
    public async Task Switch_asks_first_and_says_trains_stop() {
        var cut = await RenderAsync();

        ButtonIn(Row(cut, "branch"), "Switch").Click();

        Assert.That(cut.Find(".dcc-confirm-question").TextContent, Is.EqualTo(Confirm));
        Assert.That(_control.Calls.Any(c => c.Method == "SwitchLayoutAsync"), Is.False, "nothing is done before Switch");

        Button(cut, "Keep this layout").Click();
        Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty);

        ButtonIn(Row(cut, "branch"), "Switch").Click();
        await cut.InvokeAsync(() => Button(cut, "Switch").Click());

        Assert.That(_control.Calls.Single(c => c.Method == "SwitchLayoutAsync").Args[0], Is.EqualTo("branch"));
    }

    [Test]
    public async Task While_it_switches_it_says_so() {
        var release = new TaskCompletionSource();
        _control.OnCall = m => m == "SwitchLayoutAsync" ? release.Task : Task.CompletedTask;
        var cut = await RenderAsync();
        ButtonIn(Row(cut, "branch"), "Switch").Click();

        _ = cut.InvokeAsync(() => Button(cut, "Switch").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Switching…")), Wait);
        release.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Not.Contain("Switching…")), Wait);
    }

    [Test]
    public async Task A_switch_reads_the_list_again_when_the_server_restarts() {
        var cut = await RenderAsync();
        _control.LayoutList = _control.LayoutList with {
            Current = "branch", Layouts = _control.LayoutList.Layouts.Select(l => l with { Current = l.Folder == "branch" }).ToList()
        };

        await _control.RaiseAsync(new ServiceRestarted());

        cut.WaitForAssertion(() => Assert.That(Row(cut, "branch").TextContent, Does.Contain("Loaded")), Wait);
    }

    [Test]
    public async Task A_refused_switch_shows_every_message() {
        _control.EditReply = EditResult.Refused(["first problem: it's long", "second problem"]);
        var cut = await RenderAsync();
        ButtonIn(Row(cut, "branch"), "Switch").Click();

        await cut.InvokeAsync(() => Button(cut, "Switch").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent,
            Does.Contain("Not switched").And.Contain("first problem: it's long").And.Contain("second problem")), Wait);
    }

    [Test]
    public async Task A_switch_that_fails_shows_its_message() {
        var cut = await RenderAsync();
        ButtonIn(Row(cut, "branch"), "Switch").Click();
        _control.ServerError = new InvalidOperationException("There is no layout 'branch'");

        await cut.InvokeAsync(() => Button(cut, "Switch").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("There is no layout 'branch'")), Wait);
    }

    [Test]
    public async Task A_new_layout_as_a_copy_sends_copy_of() {
        var cut = await RenderAsync();
        Button(cut, "+ New layout").Click();

        Assert.That(Field(cut, "Start from").QuerySelectorAll("option").Select(o => o.TextContent.Trim()),
            Is.EqualTo(new[] { "Empty", "A copy of Main line", "A copy of Branch line", "A copy of broken" }));
        Field(cut, "Folder name").Input("club");
        Field(cut, "Layout name").Input("Club night");
        Field(cut, "Start from").Change("main");
        await cut.InvokeAsync(() => Button(cut, "Make the layout").Click());

        Assert.That(_control.Calls.Single(c => c.Method == "CreateLayoutAsync").Args[0], Is.EqualTo(new NewLayoutRequest("club", "Club night", "main")));
        cut.WaitForAssertion(() => Assert.That(Row(cut, "club").TextContent, Does.Contain("Club night")), Wait);
        Assert.That(Row(cut, "club").TextContent, Does.Not.Contain("Loaded"), "switching to it is a separate step");
    }

    [Test]
    public async Task An_empty_new_layout_sends_no_copy_and_no_blank_name() {
        var cut = await RenderAsync();
        Button(cut, "+ New layout").Click();

        Field(cut, "Folder name").Input(" club ");
        await cut.InvokeAsync(() => Button(cut, "Make the layout").Click());

        Assert.That(_control.Calls.Single(c => c.Method == "CreateLayoutAsync").Args[0], Is.EqualTo(new NewLayoutRequest("club")));
    }

    [Test]
    public async Task Make_is_disabled_without_a_folder_name() {
        var cut = await RenderAsync();
        Button(cut, "+ New layout").Click();

        var make = Button(cut, "Make the layout");

        Assert.That(make.HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find($"[id='{make.GetAttribute("aria-describedby")}']").TextContent.Trim(), Is.EqualTo("A folder name is needed"));
    }

    [Test]
    public async Task A_refused_create_shows_the_servers_message() {
        _control.CreateLayoutError = new InvalidOperationException("There is already a layout 'main'");
        var cut = await RenderAsync();
        Button(cut, "+ New layout").Click();

        Field(cut, "Folder name").Input("main");
        await cut.InvokeAsync(() => Button(cut, "Make the layout").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("There is already a layout 'main'")), Wait);
        Assert.That(Field(cut, "Folder name").GetAttribute("value"), Is.EqualTo("main"), "the typing is kept");
    }

    [Test]
    public async Task A_server_with_one_layout_says_how_to_keep_several() {
        _control.LayoutList = new LayoutsReply(false, "layout", [new LayoutInfo("layout", "Only one", Saved, true, null, true)]);

        var cut = await RenderAsync();

        Assert.That(cut.Find("p.dcc-list-foot").TextContent.Trim(),
            Is.EqualTo("This server keeps one layout: start it on a folder whose name can name a layout, or with --layouts <folder>, to keep several."));
        Assert.That(cut.FindAll(".dcc-ptitle button"), Is.Empty, "no new or copy");
        Assert.That(Row(cut, "layout").TextContent, Does.Contain("Only one").And.Contain("Loaded"));
        Assert.That(cut.FindAll("label").Select(l => l.TextContent.Trim()), Does.Not.Contain("Folder name"));
        Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Does.Not.Contain("New layout"));
    }

    [Test]
    public async Task A_list_that_cannot_be_read_says_why() {
        _control.ServerError = new InvalidOperationException("the server is busy");

        var cut = await RenderAsync(wait: false);

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("The layouts could not be read: the server is busy")), Wait);
    }

    // ---- helpers

    private static IElement Row(IRenderedComponent<Layouts> cut, string folder) =>
        cut.FindAll("tr.dcc-layout").FirstOrDefault(r => r.GetAttribute("data-folder") == folder)
        ?? throw new AssertionException($"no row for {folder} in {cut.Markup}");

    private static IElement Field(IRenderedComponent<Layouts> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}'");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static IReadOnlyList<string> Cells(IElement row) => row.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToList();

    private static IElement Button(IRenderedComponent<Layouts> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {scope.OuterHtml}");

    private async Task<IRenderedComponent<Layouts>> RenderAsync(bool wait = true) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<Layouts>(p => p.AddCascadingValue(_session!.State!));
        if (wait) cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-layout"), Is.Not.Empty), Wait);
        return cut;
    }
}
