using AngleSharp.Dom;
using Bunit;
using DCCRailway.Service.Config;
using DCCRailway.Web.Components;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>Settings › Words (prototype §6): the words this device's style uses for states, a choice per kind.</summary>
[TestFixture]
public class WordsPageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly StyleConfig Mine = Styles.Default with { Id = "mine", Name = "Mine", Words = new StyleWords { Turnout = "main-turnout" } };

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakeDeviceStore _store = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton(new StyleChoice(_store));
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with { Config = s.Config with { Styles = [Mine] } });
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<WordsPage>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<WordsPage>(p => p.AddCascadingValue(_session.State));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("table.dcc-list[data-kind='words'] tbody tr"), Has.Count.EqualTo(6)), Wait);
        return cut;
    }

    private static IElement Row(IRenderedComponent<WordsPage> cut, string kind) =>
        cut.FindAll("table.dcc-list[data-kind='words'] tbody tr").Single(r => r.QuerySelector("td")!.TextContent.Trim() == kind);

    private static string Picked(IElement row) => row.QuerySelector(".dcc-seg input:checked")!.ParentElement!.TextContent.Trim();

    [Test]
    public async Task Lists_each_kind_with_its_choices_and_how_it_looks() {
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(cut.FindAll("table.dcc-list[data-kind='words'] th").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Kind", "Words", "Looks like" }));
            Assert.That(cut.FindAll("table.dcc-list[data-kind='words'] tbody tr td:first-child").Select(d => d.TextContent.Trim()),
                Is.EqualTo(new[] { "Turnout", "Sensor", "Block", "Light", "Track power", "Not known" }));
            Assert.That(Row(cut, "Turnout").QuerySelectorAll(".dcc-seg label").Select(l => l.TextContent.Trim()),
                Is.EqualTo(new[] { "Closed / Thrown", "Normal / Reverse", "Straight / Diverging", "Main / Turnout" }));
            Assert.That(Picked(Row(cut, "Sensor")), Is.EqualTo("Occupied / Free"));
            Assert.That(Row(cut, "Turnout").QuerySelector("td:last-child")!.TextContent, Does.Contain("t1 Closed").And.Contain("t2 Thrown"));
            Assert.That(Row(cut, "Sensor").QuerySelectorAll(".dcc-lampdot--occupied"), Has.Length.EqualTo(1), "amber for occupied");
        });
    }

    [Test]
    public async Task A_built_in_styles_words_cannot_change() {
        var cut = await RenderAsync(); // Cobalt
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-sbar h2").TextContent.Trim(), Is.EqualTo("Words for states · Cobalt"));
            Assert.That(cut.FindAll(".dcc-seg input").Select(i => i.HasAttribute("disabled")), Is.All.True);
            Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()), Does.Not.Contain("Save"));
            Assert.That(cut.Find(".dcc-words-fixed").TextContent, Does.Contain("Built-in styles are fixed: make a copy to change its words"));
            Assert.That(cut.Find(".dcc-words-fixed a").GetAttribute("href"), Is.EqualTo("add/styles?from=cobalt"));
        });
    }

    [Test]
    public async Task Saving_words_saves_your_style() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Main / Turnout")), Wait);
        Row(cut, "Block").QuerySelectorAll(".dcc-seg input")[2].Change(true);
        Assert.That(Row(cut, "Block").QuerySelector("td:last-child")!.TextContent, Does.Contain("Block A Empty"), "the sample follows at once");
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click();
        cut.WaitForAssertion(() => Assert.That(Sent().Words, Is.EqualTo(new StyleWords {
            Turnout = "main-turnout", Sensor = "occupied-free", Block = "busy-empty", Light = "on-off", Power = "on-off", NotKnown = "not-known" })), Wait);
    }

    [Test]
    public async Task Put_back_sets_cobalts_words() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() == "Put back Cobalt's words"), Is.True), Wait);
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Put back Cobalt's words").Click();
        Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Closed / Thrown"));
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click();
        cut.WaitForAssertion(() => Assert.That(Sent().Words, Is.EqualTo(WordChoices.Default)), Wait);
    }

    [Test]
    public async Task Cancel_puts_the_saved_words_back() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Main / Turnout")), Wait);
        Row(cut, "Turnout").QuerySelectorAll(".dcc-seg input")[0].Change(true);
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Cancel").Click();
        Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Main / Turnout"));
    }

    [Test]
    public async Task An_edit_elsewhere_in_the_config_keeps_the_unsaved_picks() {
        _store.Values[StyleChoice.Key] = "mine";
        var cut = await RenderAsync();
        cut.WaitForAssertion(() => Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Main / Turnout")), Wait);
        Row(cut, "Turnout").QuerySelectorAll(".dcc-seg input")[1].Change(true);
        var s = _control.State;
        _control.State = s with { Config = s.Config with { Name = "Renamed", Styles = [Mine with { }] } }; // new objects, same style
        await _control.RaiseAsync(new DCCRailway.Service.Config.ConfigChanged(new HashSet<string> { "railway" }, []));
        cut.WaitForAssertion(() => Assert.That(_session!.State!.Snapshot.Config.Name, Is.EqualTo("Renamed")), Wait);
        Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Normal / Reverse"));
    }

    [Test]
    public async Task A_style_that_is_gone_shows_cobalts_words() {
        _store.Values[StyleChoice.Key] = "gone";
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-sbar h2").TextContent.Trim(), Is.EqualTo("Words for states · Cobalt"));
            Assert.That(Picked(Row(cut, "Turnout")), Is.EqualTo("Closed / Thrown"));
        });
    }

    [Test]
    public void The_tabs_are_the_prototypes_seven() =>
        Assert.That(SettingsTabs.Tabs.Select(t => (t.Text, t.Href)), Is.EqualTo(new[] {
            ("Layout", "settings"), ("Appearance", "settings/appearance"), ("Words", "settings/words"), ("Throttles", "settings/throttles"),
            ("Plan", "settings/plan"), ("Panels", "settings/panels"), ("Import and backup", "settings/backup") }));

    [Test]
    public async Task The_page_is_settings_with_the_words_tab_current() {
        var cut = await RenderAsync();
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-ptitle h1").TextContent.Trim(), Is.EqualTo("Settings"));
            Assert.That(cut.Find(".dcc-settings-tabs [aria-current='page']").TextContent.Trim(), Is.EqualTo("Words"));
        });
    }

    private StyleConfig Sent() {
        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;
        var item = edits.Last() switch { ConfigEdit.Update u => u.Item.GetRawText(), var e => throw new AssertionException(e.ToString()) };
        return System.Text.Json.JsonSerializer.Deserialize<StyleConfig>(item, DCCRailway.Service.Api.ApiJson.Options)!;
    }
}
