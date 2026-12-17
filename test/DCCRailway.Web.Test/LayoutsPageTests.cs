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
                new LayoutInfo("main", "Main line", Saved, true, null, true),
                new LayoutInfo("branch", "Branch line", null, true, null, false),
                new LayoutInfo("broken", null, Saved, false, "turnout t9: connection 'x' does not exist", false)
            ])
        };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_list_marks_the_loaded_layout_and_a_failing_one_has_no_switch() {
        var cut = await RenderAsync();

        var main = Row(cut, "main");
        Assert.Multiple(() => {
            Assert.That(main.TextContent, Does.Contain("Main line").And.Contain("Loaded now")
                .And.Contain("Last saved " + Saved.ToLocalTime().ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(main.QuerySelectorAll("button"), Is.Empty);
            Assert.That(Row(cut, "branch").TextContent, Does.Contain("Never saved"));
            Assert.That(ButtonIn(Row(cut, "branch"), "Switch to Branch line"), Is.Not.Null);
            Assert.That(Row(cut, "broken").TextContent, Does.Contain("Has a problem: turnout t9: connection 'x' does not exist"));
            Assert.That(Row(cut, "broken").QuerySelectorAll("button"), Is.Empty);
        });
    }

    [Test]
    public async Task Switch_asks_first_and_says_trains_stop() {
        var cut = await RenderAsync();

        ButtonIn(Row(cut, "branch"), "Switch to Branch line").Click();

        Assert.That(cut.Find(".dcc-confirm-question").TextContent, Is.EqualTo(Confirm));
        Assert.That(_control.Calls.Any(c => c.Method == "SwitchLayoutAsync"), Is.False, "nothing is done before Switch");

        Button(cut, "Keep this layout").Click();
        Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty);

        ButtonIn(Row(cut, "branch"), "Switch to Branch line").Click();
        await cut.InvokeAsync(() => Button(cut, "Switch").Click());

        Assert.That(_control.Calls.Single(c => c.Method == "SwitchLayoutAsync").Args[0], Is.EqualTo("branch"));
    }

    [Test]
    public async Task While_it_switches_it_says_so() {
        var release = new TaskCompletionSource();
        _control.OnCall = m => m == "SwitchLayoutAsync" ? release.Task : Task.CompletedTask;
        var cut = await RenderAsync();
        ButtonIn(Row(cut, "branch"), "Switch to Branch line").Click();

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

        cut.WaitForAssertion(() => Assert.That(Row(cut, "branch").TextContent, Does.Contain("Loaded now")), Wait);
    }

    [Test]
    public async Task A_refused_switch_shows_every_message() {
        _control.EditReply = EditResult.Refused(["first problem: it's long", "second problem"]);
        var cut = await RenderAsync();
        ButtonIn(Row(cut, "branch"), "Switch to Branch line").Click();

        await cut.InvokeAsync(() => Button(cut, "Switch").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent,
            Does.Contain("Not switched").And.Contain("first problem: it's long").And.Contain("second problem")), Wait);
    }

    [Test]
    public async Task A_switch_that_fails_shows_its_message() {
        var cut = await RenderAsync();
        ButtonIn(Row(cut, "branch"), "Switch to Branch line").Click();
        _control.ServerError = new InvalidOperationException("There is no layout 'branch'");

        await cut.InvokeAsync(() => Button(cut, "Switch").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("There is no layout 'branch'")), Wait);
    }

    [Test]
    public async Task A_new_layout_as_a_copy_sends_copy_of() {
        var cut = await RenderAsync();

        Assert.That(Field(cut, "Start from").QuerySelectorAll("option").Select(o => o.TextContent.Trim()),
            Is.EqualTo(new[] { "Empty", "A copy of Main line", "A copy of Branch line", "A copy of broken" }));
        Field(cut, "Folder name").Input("club");
        Field(cut, "Layout name").Input("Club night");
        Field(cut, "Start from").Change("main");
        await cut.InvokeAsync(() => Button(cut, "Make the layout").Click());

        Assert.That(_control.Calls.Single(c => c.Method == "CreateLayoutAsync").Args[0], Is.EqualTo(new NewLayoutRequest("club", "Club night", "main")));
        cut.WaitForAssertion(() => Assert.That(Row(cut, "club").TextContent, Does.Contain("Club night")), Wait);
        Assert.That(Row(cut, "club").TextContent, Does.Not.Contain("Loaded now"), "switching to it is a separate step");
    }

    [Test]
    public async Task An_empty_new_layout_sends_no_copy_and_no_blank_name() {
        var cut = await RenderAsync();

        Field(cut, "Folder name").Input(" club ");
        await cut.InvokeAsync(() => Button(cut, "Make the layout").Click());

        Assert.That(_control.Calls.Single(c => c.Method == "CreateLayoutAsync").Args[0], Is.EqualTo(new NewLayoutRequest("club")));
    }

    [Test]
    public async Task Make_is_disabled_without_a_folder_name() {
        var cut = await RenderAsync();

        var make = Button(cut, "Make the layout");

        Assert.That(make.HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find($"[id='{make.GetAttribute("aria-describedby")}']").TextContent.Trim(), Is.EqualTo("A folder name is needed"));
    }

    [Test]
    public async Task A_refused_create_shows_the_servers_message() {
        _control.CreateLayoutError = new InvalidOperationException("There is already a layout 'main'");
        var cut = await RenderAsync();

        Field(cut, "Folder name").Input("main");
        await cut.InvokeAsync(() => Button(cut, "Make the layout").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("There is already a layout 'main'")), Wait);
        Assert.That(Field(cut, "Folder name").GetAttribute("value"), Is.EqualTo("main"), "the typing is kept");
    }

    [Test]
    public async Task A_server_with_one_layout_says_how_to_keep_several() {
        _control.LayoutList = new LayoutsReply(false, "layout", [new LayoutInfo("layout", "Only one", Saved, true, null, true)]);

        var cut = await RenderAsync();

        Assert.That(cut.Markup, Does.Contain("This server keeps one layout. Start it with --layouts &lt;folder&gt; to keep several."));
        Assert.That(Row(cut, "layout").TextContent, Does.Contain("Only one").And.Contain("Loaded now"));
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
        cut.FindAll(".dcc-layout").FirstOrDefault(r => r.QuerySelector(".dcc-layout-folder")?.TextContent.Trim() == folder)
        ?? throw new AssertionException($"no row for {folder} in {cut.Markup}");

    private static IElement Field(IRenderedComponent<Layouts> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}'");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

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
