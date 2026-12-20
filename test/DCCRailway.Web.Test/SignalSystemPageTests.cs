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

namespace DCCRailway.Web.Test;

/// <summary>A signal system's page: its heads and lamps, its aspects in order with each lamp off, on or flashing, drawn and said in words.</summary>
[TestFixture]
public class SignalSystemPageTests {
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with { SignalSystems = [ThreeLamp()] } });
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    internal static SignalSystemConfig ThreeLamp() {
        static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Main(string red, string yellow, string green) =>
            new Dictionary<string, IReadOnlyDictionary<string, string>> { ["main"] = new Dictionary<string, string> { ["red"] = red, ["yellow"] = yellow, ["green"] = green } };
        return new SignalSystemConfig("three-lamp", new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> {
            ["Clear"] = Main("off", "off", "on"), ["Approach"] = Main("off", "flash", "off"), ["Stop"] = Main("on", "off", "off")
        });
    }

    [Test]
    public async Task A_saved_system_opens_as_its_grid() {
        var cut = await RenderAsync("signal-systems/three-lamp");

        Assert.Multiple(() => {
            Assert.That(AspectNames(cut), Is.EqualTo(new[] { "Clear", "Approach", "Stop" }));
            Assert.That(Select(cut, Aspect(cut, 1), "main yellow").GetAttribute("value"), Is.EqualTo("flash"));
            Assert.That(Lamps(cut, cut.Find("fieldset.dcc-system-head")), Is.EqualTo(new[] { "red", "yellow", "green" }));
        });
    }

    [Test]
    public async Task Choosing_flashing_and_saving_sends_flash() {
        var cut = await RenderAsync("signal-systems/three-lamp");

        Select(cut, Aspect(cut, 0), "main yellow").Change("flash");
        await SaveAsync(cut);

        Assert.That(Sent().Aspects["Clear"]["main"]["yellow"], Is.EqualTo("flash"));
    }

    [Test]
    public async Task Up_and_down_reorder_the_aspects_and_save_in_that_order() {
        var cut = await RenderAsync("signal-systems/three-lamp");

        Named(cut, "Move Stop up").Click();
        Assert.That(AspectNames(cut), Is.EqualTo(new[] { "Clear", "Stop", "Approach" }));
        Named(cut, "Move Clear down").Click();
        await SaveAsync(cut);

        Assert.That(Sent().Aspects.Keys, Is.EqualTo(new[] { "Stop", "Clear", "Approach" }));
    }

    [Test]
    public async Task A_repeated_aspect_name_stops_save_with_why() {
        var cut = await RenderAsync("signal-systems/three-lamp");

        Type(cut, Aspect(cut, 0), "Aspect name", "Stop");

        Assert.Multiple(() => {
            Assert.That(Button(cut, "Save").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Markup, Does.Contain("two aspects are called Stop"));
        });
    }

    [Test]
    public async Task The_drawing_says_each_aspect_in_words() {
        var cut = await RenderAsync("signal-systems/three-lamp");
        var approach = Aspect(cut, 1);

        Assert.Multiple(() => {
            Assert.That(approach.QuerySelector(".dcc-aspect-words")!.TextContent.Trim(), Is.EqualTo("main: yellow flashing"));
            Assert.That(approach.QuerySelector("svg[role=img]")!.GetAttribute("aria-label"), Is.EqualTo("main: red off, yellow flashing, green off"));
            Assert.That(approach.QuerySelectorAll("svg .dcc-lamp-flash"), Has.Length.EqualTo(1));
        });
    }

    [Test]
    public async Task Adding_a_system_starts_with_one_head_of_three_lamps() {
        var cut = await RenderAsync("add/signal-systems");
        Type(cut, cut.Find(".dcc-form"), "Id", "two-lamp");
        Button(cut, "Add an aspect").Click();

        Assert.Multiple(() => {
            Assert.That(Lamps(cut, cut.Find("fieldset.dcc-system-head")), Is.EqualTo(new[] { "red", "yellow", "green" }));
            Assert.That(AspectNames(cut), Is.EqualTo(new[] { "Aspect 1" }));
            Assert.That(Aspect(cut, 0).QuerySelector(".dcc-aspect-words")!.TextContent.Trim(), Is.EqualTo("head1: all off"));
        });
    }

    [Test]
    public async Task Renaming_a_lamp_keeps_each_aspects_setting() {
        var cut = await RenderAsync("signal-systems/three-lamp");
        var head = cut.Find("fieldset.dcc-system-head");
        Type(cut, head.QuerySelectorAll(".dcc-system-lamp")[1], "Lamp colour", "amber");

        await SaveAsync(cut);

        Assert.That(Sent().Aspects["Approach"]["main"]["amber"], Is.EqualTo("flash"));
    }

    [Test]
    public async Task Try_it_waits_for_unsaved_changes() {
        var cut = await RenderAsync("signal-systems/three-lamp");
        Assert.That(cut.FindAll(".dcc-system-try"), Has.Count.EqualTo(1));

        Select(cut, Aspect(cut, 0), "main yellow").Change("flash");

        Assert.That(cut.Find(".dcc-system-try").TextContent, Does.Contain("No signal uses this signal system yet.").Or.Contain("Save first"));
        Assert.That(cut.FindComponent<DCCRailway.Web.Editing.SignalSystemTry>().Instance.Unsaved, Is.True);
    }

    [Test]
    public async Task A_new_version_loaded_clears_the_old_problem() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        string? problem = "unset";
        var cut = _ctx.Render<DCCRailway.Web.Editing.SignalSystemFields>(p => p.Add(c => c.Item, ThreeLamp()).Add(c => c.ProblemChanged, (string? x) => problem = x));
        var aspect = cut.FindAll("li.dcc-aspect")[0];
        var l = aspect.QuerySelectorAll("label").First(e => e.TextContent.Trim() == "Aspect name");
        cut.Find($"[id='{l.GetAttribute("for")}']").Input("Stop");
        Assert.That(problem, Is.EqualTo("two aspects are called Stop"));

        cut.Render(p => p.Add(c => c.Item, ThreeLamp()));

        Assert.That(problem, Is.Null);
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private SignalSystemConfig Sent() {
        var edit = ((IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!).Last();
        var text = edit switch { ConfigEdit.Add a => a.Item.GetRawText(), ConfigEdit.Update u => u.Item.GetRawText(), _ => throw new AssertionException(edit.ToString()) };
        return JsonSerializer.Deserialize<SignalSystemConfig>(text, ApiJson.Options)!;
    }

    private static IElement Aspect(IRenderedComponent<SignalSystemItem> cut, int n) => cut.FindAll("li.dcc-aspect")[n];

    private static IReadOnlyList<string> AspectNames(IRenderedComponent<SignalSystemItem> cut) =>
        [.. cut.FindAll("li.dcc-aspect").Select(a => Field(cut, a, "Aspect name").GetAttribute("value") ?? "")];

    private static IReadOnlyList<string> Lamps(IRenderedComponent<SignalSystemItem> cut, IElement head) =>
        [.. head.QuerySelectorAll(".dcc-system-lamp").Select(l => Field(cut, l, "Lamp colour").GetAttribute("value") ?? "")];

    private static IElement Field(IRenderedComponent<SignalSystemItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static IElement Select(IRenderedComponent<SignalSystemItem> cut, IElement scope, string label) => Field(cut, scope, label);

    private static void Type(IRenderedComponent<SignalSystemItem> cut, IElement scope, string label, string value) {
        var input = Field(cut, scope, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static IElement Button(IRenderedComponent<SignalSystemItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}'");

    private static IElement Named(IRenderedComponent<SignalSystemItem> cut, string name) =>
        cut.FindAll("button").FirstOrDefault(b => b.GetAttribute("aria-label") == name) ?? throw new AssertionException($"no button named '{name}'");

    private static async Task SaveAsync(IRenderedComponent<SignalSystemItem> cut) {
        var save = Button(cut, "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    private async Task<IRenderedComponent<SignalSystemItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('/');
        var id = parts[0] == "add" ? null : parts[1];
        return _ctx.Render<SignalSystemItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }
}
