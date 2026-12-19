using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The panel editor's page: opened from the config, its fields, its drawing, undo and redo, saved as one batch.</summary>
[TestFixture]
public class PanelItemTests {
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    internal static readonly PanelConfig Yard = new("yard", 4, 3, [
        new PieceConfig("straight", 0, 1) { Line = "main" }, new PieceConfig("straight", 1, 1) { Line = "main" },
        new PieceConfig("straight", 2, 1) { Line = "main" }, new PieceConfig("straight", 3, 1) { Line = "main" }
    ]) { Name = "Yard" };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Railway([Yard]));
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task Opening_a_panel_shows_its_fields_and_drawing() {
        var cut = await RenderAsync("panels/yard");

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Panel yard"));
            Assert.That(Field(cut, "Id").GetAttribute("value"), Is.EqualTo("yard"));
            Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Yard"));
            Assert.That(Field(cut, "Columns").GetAttribute("value"), Is.EqualTo("4"));
            Assert.That(Field(cut, "Rows").GetAttribute("value"), Is.EqualTo("3"));
            Assert.That(cut.Find(".dcc-editor-sheet").GetAttribute("style"), Does.Contain("width: 160px"));
            Assert.That(cut.FindAll(".dcc-editor-sheet [inert] svg.dcc-panel [data-piece]"), Has.Count.EqualTo(4));
            Assert.That(cut.FindAll(".dcc-editor-grid line"), Has.Count.EqualTo(5 + 4), "a line at every column and row edge");
            Assert.That(cut.FindAll("[stroke-dasharray]"), Is.Empty, "the grid is solid: dashed means hidden track");
        });
    }

    [Test]
    public async Task Adding_a_panel_saves_one_add_edit() {
        var cut = await RenderAsync("add/panels");

        Type(cut, "Id", " loft ");
        Type(cut, "Name", "Loft");
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
        var edit = SentEdits().Single();
        Assert.That(edit, Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)edit).Kind, Is.EqualTo(ConfigKind.Panels));
        Assert.That(Sent() is { Id: "loft", Name: "Loft", Cols: 12, Rows: 6 });
        Assert.That(Sent().Pieces, Is.Empty);
    }

    [Test]
    public async Task Renaming_and_resizing_save_one_batch() {
        var cut = await RenderAsync("panels/yard");

        Type(cut, "Id", "yard-2");
        Change(cut, "Columns", "6");
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
        Assert.That(_control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(1));
        Assert.That(SentEdits().First(), Is.InstanceOf<ConfigEdit.Rename>());
        Assert.That(Sent() is { Id: "yard-2", Cols: 6, Rows: 3 });
        Assert.That(Sent().Pieces, Is.EqualTo(Yard.Pieces));
    }

    [Test]
    public async Task A_refused_save_shows_the_checker_and_keeps_the_drawing() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("panel 'yard': piece 4 (straight) at 3,1 is outside the 2 × 3 grid", "panels", "yard")]);
        var cut = await RenderAsync("panels/yard");
        Change(cut, "Columns", "2");
        var address = Nav.Uri;

        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(cut.Find(".dcc-checker").TextContent, Does.Contain("piece 4 (straight) at 3,1 is outside the 2 × 3 grid")), Wait);
        Assert.Multiple(() => {
            Assert.That(Nav.Uri, Is.EqualTo(address), "the page stays");
            Assert.That(Field(cut, "Columns").GetAttribute("value"), Is.EqualTo("2"));
            Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.False, "the history is kept");
        });
    }

    [Test]
    public async Task Shrinking_the_grid_lists_the_pieces_left_outside() {
        var cut = await RenderAsync("panels/yard");

        Change(cut, "Columns", "2");

        var check = cut.Find(".dcc-plan-check");
        Assert.That(check.TextContent, Does.Contain("piece 3 (straight) at 2,1 is outside the 2 × 3 grid")
                                          .And.Contain("piece 4 (straight) at 3,1 is outside the 2 × 3 grid"));
    }

    [Test]
    public async Task Undo_and_redo_step_through_field_changes() {
        var cut = await RenderAsync("panels/yard");
        Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.True);

        Change(cut, "Columns", "6");
        Change(cut, "Rows", "5");
        Act(() => Button(cut, "Undo").Click());
        Assert.That((Value(cut, "Columns"), Value(cut, "Rows")), Is.EqualTo(("6", "3")));
        Act(() => Button(cut, "Undo").Click());
        Assert.That((Value(cut, "Columns"), Value(cut, "Rows")), Is.EqualTo(("4", "3")));
        Assert.That(Button(cut, "Undo").HasAttribute("disabled"), Is.True);
        Act(() => Button(cut, "Redo").Click());
        Assert.That(Value(cut, "Columns"), Is.EqualTo("6"));
        Assert.That(cut.Find(".dcc-editor-sheet").GetAttribute("style"), Does.Contain("width: 240px"));
    }

    [Test]
    public async Task Undo_changes_only_the_draft_until_save() {
        var cut = await RenderAsync("panels/yard");

        Change(cut, "Columns", "6");
        Act(() => Button(cut, "Undo").Click());
        Act(() => Button(cut, "Redo").Click());

        Assert.That(_control.Calls.Where(c => c.Method == "EditAsync"), Is.Empty);
    }

    [Test]
    public async Task A_change_elsewhere_shows_the_notice() {
        var cut = await RenderAsync("panels/yard");

        _control.State = Railway([Yard with { Cols = 9 }]);
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "panels" }, []));

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("This panel was changed elsewhere after you opened it.")), Wait);
    }

    [Test]
    public async Task A_missing_panel_says_so() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("panels/gone");
        var cut = _ctx.Render<PanelItem>(p => p.Add(c => c.Id, "gone").AddCascadingValue(_session!.State!));

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("There is no panel gone on this layout.")), Wait);
    }

    // ---- helpers, shared with the canvas and tray tests

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private PanelConfig Sent() => JsonSerializer.Deserialize<PanelConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    internal static IElement Field(IRenderedComponent<PanelItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}'");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    internal static string? Value(IRenderedComponent<PanelItem> cut, string label) => Field(cut, label).GetAttribute("value");

    internal static void Type(IRenderedComponent<PanelItem> cut, string label, string value) => Act(() => {
        var input = Field(cut, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    });

    internal static void Change(IRenderedComponent<PanelItem> cut, string label, string value) => Act(() => Field(cut, label).Change(value));

    internal static IElement Button(IRenderedComponent<PanelItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text || b.GetAttribute("aria-label") == text)
        ?? throw new AssertionException($"no button '{text}'");

    private static async Task SaveAsync(IRenderedComponent<PanelItem> cut) {
        IElement? save = null;
        cut.Eventually(() => {
            save = Button(cut, "Save");
            Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        }, Wait);
        await cut.InvokeAsync(() => save!.Click());
    }

    private async Task<IRenderedComponent<PanelItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[1]);
        var cut = _ctx.Render<PanelItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
        cut.Eventually(() => Assert.That(cut.FindAll("label").Any(l => l.TextContent.Trim() == "Id"), Is.True), Wait);
        return cut;
    }
}
