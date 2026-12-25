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

namespace DCCRailway.Web.Test;

/// <summary>A line's page, from Plan settings: change a built-in line (adds one of the same id), or edit the layout's own.</summary>
[TestFixture]
public class LineItemTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with { Lines = [new LineConfig("branch", "#123456", 3) { Name = "Branch" }] } });
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task Changing_a_built_in_adds_a_line_of_the_same_id() {
        var cut = await RenderAsync("add/lines?like=main-2");
        Assert.That((Value(cut, "Id"), ColourPicking.Shown(cut.FindAll(".dcc-colour-field"), "Colour"), Value(cut, "Width")), Is.EqualTo(("main-2", "#1565C0", "6")));

        ColourPicking.Pick(() => cut.FindAll(".dcc-colour-field"), "Colour", "#FF0000");
        await SaveAsync(cut);

        var edit = SentEdits().Single();
        Assert.That(edit, Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)edit).Kind, Is.EqualTo(ConfigKind.Lines));
        Assert.That(Sent(), Is.EqualTo(new LineConfig("main-2", "#FF0000", 6) { Name = "Main line 2" }));
    }

    [Test]
    public async Task Editing_an_own_line_saves_an_update() {
        var cut = await RenderAsync("settings/lines/branch");
        Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Line branch"));

        Act(() => Field(cut, "Width").Change("8"));
        await SaveAsync(cut);

        Assert.That(SentEdits().Single(), Is.InstanceOf<ConfigEdit.Update>());
        Assert.That(Sent(), Is.EqualTo(new LineConfig("branch", "#123456", 8) { Name = "Branch" }));
    }

    [Test]
    public async Task A_refused_save_shows_the_checker() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("line 'branch': width must be 1 to 20, got 30", "lines", "branch")]);
        var cut = await RenderAsync("settings/lines/branch");

        Act(() => Field(cut, "Width").Change("30"));
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(cut.Find(".dcc-checker").TextContent, Does.Contain("width must be 1 to 20, got 30")), Wait);
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private LineConfig Sent() => JsonSerializer.Deserialize<LineConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    private static IElement Field(IRenderedComponent<LineItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}'");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static string? Value(IRenderedComponent<LineItem> cut, string label) => Field(cut, label).GetAttribute("value");

    private async Task SaveAsync(IRenderedComponent<LineItem> cut) {
        IElement? save = null;
        cut.Eventually(() => {
            save = cut.FindAll("button").First(b => b.TextContent.Trim() == "Save");
            Assert.That(save.HasAttribute("disabled"), Is.False);
        }, Wait);
        await cut.InvokeAsync(() => save!.Click());
        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
    }

    private async Task<IRenderedComponent<LineItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[2]);
        var cut = _ctx.Render<LineItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
        cut.Eventually(() => Assert.That(cut.FindAll("label").Any(l => l.TextContent.Trim() == "Id"), Is.True), Wait);
        return cut;
    }
}
