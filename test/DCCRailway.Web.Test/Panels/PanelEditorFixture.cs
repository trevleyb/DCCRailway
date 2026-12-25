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
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>What the panel editor's tests share: a railway with a drawn panel and an empty one, the page, and its controls.</summary>
public abstract class PanelEditorFixture {
    protected static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>A straight run along row 1 of a 4 × 3 grid.</summary>
    protected static readonly PanelConfig Yard = new("yard", 4, 3, [
        new PieceConfig("straight", 0, 1) { Line = "main" }, new PieceConfig("straight", 1, 1) { Line = "main" },
        new PieceConfig("straight", 2, 1) { Line = "main" }, new PieceConfig("straight", 3, 1) { Line = "main" }
    ]) { Name = "Yard" };

    /// <summary>An empty 6 × 4 grid.</summary>
    protected static readonly PanelConfig Loft = new("loft", 6, 4, []);

    protected BunitContext Ctx = null!;
    protected FakeControl Control = null!;
    protected FakeDeviceStore Device = null!;
    private RailwaySession? _session;

    /// <summary>The panels the railway has; Yard and Loft unless a test says otherwise before it renders.</summary>
    protected IReadOnlyList<PanelConfig> Panels = [];

    [SetUp]
    public void SetUpEditor() {
        PanelItem.AutoSaveDelay = TimeSpan.Zero; // each change saves at once, so a test sees its save without waiting
        Ctx = new BunitContext();
        Ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        Ctx.Services.AddRadzenComponents();
        Device = new FakeDeviceStore();
        Ctx.Services.AddSingleton<IDeviceStore>(Device);
        Control = new FakeControl(Railway([Yard, Loft]));
        Panels = []; // NUnit keeps one fixture object for all its tests: what one test set must not reach the next
        _session = null;
    }

    [TearDown]
    public async Task TearDownEditor() {
        if (_session is not null) await _session.DisposeAsync();
        await Ctx.DisposeAsync();
        await Control.DisposeAsync();
    }

    protected BunitNavigationManager Nav => (BunitNavigationManager)Ctx.Services.GetRequiredService<NavigationManager>();

    protected IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)Control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    protected PanelConfig Sent() => JsonSerializer.Deserialize<PanelConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    protected static IElement Field(IRenderedComponent<PanelItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}'");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    protected static bool HasField(IRenderedComponent<PanelItem> cut, string label) => cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    protected static string? Value(IRenderedComponent<PanelItem> cut, string label) => Field(cut, label).GetAttribute("value");

    protected static void Type(IRenderedComponent<PanelItem> cut, string label, string value) => Act(() => {
        var input = Field(cut, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    });

    protected static void Change(IRenderedComponent<PanelItem> cut, string label, object value) => Act(() => Field(cut, label).Change(value));

    protected static IElement Button(IRenderedComponent<PanelItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text || b.GetAttribute("aria-label") == text)
        ?? throw new AssertionException($"no button '{text}'");

    protected static void Click(IRenderedComponent<PanelItem> cut, string text) => Act(() => Button(cut, text).Click());

    /// <summary>Picks a mode from the tool bar, or picks up a piece from the palette by its name.</summary>
    protected static void Tool(IRenderedComponent<PanelItem> cut, string name) =>
        Act(() => (cut.FindAll("[role=toolbar] button").FirstOrDefault(b => b.TextContent.Trim() == name)
                   ?? cut.FindAll(".dcc-pe-item").FirstOrDefault(b => b.QuerySelector(".dcc-pe-name")?.TextContent.Trim() == name)
                   ?? throw new AssertionException($"no tool '{name}'")).Click());

    /// <summary>A press, a drag through the cells and a lift on the drawing, at each cell's middle.</summary>
    protected static void Drag(IRenderedComponent<PanelItem> cut, params (int Col, int Row)[] cells) {
        static PointerEventArgs At((int Col, int Row) c) => new() { OffsetX = c.Col * 40 + 20, OffsetY = c.Row * 40 + 20, PointerId = 1, IsPrimary = true };
        Act(() => cut.Find(".dcc-editor-pointer").PointerDown(At(cells[0])));
        foreach (var cell in cells.Skip(1)) Act(() => cut.Find(".dcc-editor-pointer").PointerMove(At(cell)));
        Act(() => cut.Find(".dcc-editor-pointer").PointerUp(At(cells[^1])));
    }

    /// <summary>A press and a lift on one cell.</summary>
    protected static void Press(IRenderedComponent<PanelItem> cut, int col, int row) => Drag(cut, (col, row));

    /// <summary>The picked piece as "Text at 1,1": its name, from the side panel's heading, and its cell, from "Cell 1, 1 on …".</summary>
    protected static string PickedTitle(IRenderedComponent<PanelItem> cut) {
        var cell = System.Text.RegularExpressions.Regex.Match(cut.Find(".dcc-pe-cell").TextContent, @"Cell (\d+), (\d+)");
        return $"{cut.Find(".dcc-piece-fields h2").TextContent.Trim()} at {cell.Groups[1].Value},{cell.Groups[2].Value}";
    }

    /// <summary>The pieces the drawing shows now.</summary>
    protected static int Drawn(IRenderedComponent<PanelItem> cut) => cut.FindAll(".dcc-editor-art svg.dcc-panel [data-piece]").Count;

    /// <summary>The editor saves each change as it is made: waits until it has, and nothing is left unsaved.</summary>
    protected Task SaveAsync(IRenderedComponent<PanelItem> cut) {
        cut.Eventually(() => {
            Assert.That(Control.Calls.Any(c => c.Method == "EditAsync"), Is.True, "a save was sent");
            Assert.That(cut.Find(".dcc-autosave").TextContent.Trim(), Is.EqualTo("Every change is saved as you make it"));
        }, Wait);
        return Task.CompletedTask;
    }

    protected async Task<IRenderedComponent<PanelItem>> RenderAsync(string address) {
        if (Panels.Count > 0) Control.State = Railway(Panels);
        _session ??= await Sessions.ReadyAsync(Ctx, Control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[1]);
        var cut = Ctx.Render<PanelItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
        if (id != "gone") cut.Eventually(() => Assert.That(HasField(cut, "Id"), Is.True), Wait);
        return cut;
    }
}
