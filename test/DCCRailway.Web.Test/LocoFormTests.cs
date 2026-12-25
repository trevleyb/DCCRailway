using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>A loco's page: its roster fields, tags, functions and picture.</summary>
[TestFixture]
public class LocoFormTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Layout());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private static LocoConfig Gp9() => new("gp9", 3204, "sim", true) {
        Name = "GP9", Road = "CN", RoadNumber = "4204", Note = "runs well", Status = "In service",
        Functions = [new LocoFunction(0, "Headlight"), new LocoFunction(2, "Horn", true)]
    };

    private static RailwaySnapshot Layout() => FakeControl.SnapshotOf(
        connections: [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "cab", Plugin = "NCEPowerCab" }],
        locos: [Gp9(), new LocoConfig("switcher", 42, "sim") { Status = "Stored" }, new LocoConfig("unnumbered", 0, "sim")], defaultThrottleConnection: "sim");

    // ---- the layout

    [Test] // look fixes: the loco page in sections, each with a heading, in this order
    public async Task The_fields_are_in_sections() {
        var cut = await RenderAsync("roster/gp9");

        var headings = cut.FindAll(".dcc-form-section > h2, .dcc-form-section > legend").Select(h => h.TextContent.Trim()).ToList();
        Assert.That(headings, Is.EqualTo(new[] { "The loco", "How it is driven", "Function keys", "Note" }), "R5: the sections of §2d");
        Assert.That(cut.FindAll(".dcc-form-section").First().TextContent, Does.Contain("Name").And.Contain("Owner").And.Contain("Tags"));
        Assert.That(cut.FindAll(".dcc-form-section").First().QuerySelector(".dcc-loco-photo"), Is.Not.Null, "the photo in The loco");
        Assert.That(cut.FindAll(".dcc-form-section")[1].TextContent, Does.Contain("DCC address").And.Contain("Runs through").And.Contain("Decoder"));
    }

    [Test] // 2026-12-26: an imported loco with no address yet says it cannot be driven
    public async Task A_loco_with_no_address_says_it_cannot_be_driven_yet() {
        var cut = await RenderAsync("roster/unnumbered");
        Assert.That(cut.Find(".dcc-loco-no-address").TextContent.Trim(), Is.EqualTo("No DCC address yet: this loco cannot be driven until it has one."));
        var gp9 = await RenderAsync("roster/gp9");
        Assert.That(gp9.FindAll(".dcc-loco-no-address"), Is.Empty);
    }

    [Test] // R5 (§2d): ← Roster, Drive and Decoder settings in the title
    public async Task The_title_has_roster_drive_and_decoder_settings() {
        var cut = await RenderAsync("roster/gp9");

        Assert.That(cut.FindAll(".dcc-ptitle a").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))), Is.EqualTo(new[] {
            ("← Roster", "/roster"), ("Drive", "/throttle?loco=gp9"), ("Decoder settings", "/roster/gp9/decoder")
        }));
        var add = await RenderAsync("add/locos");
        Assert.That(add.FindAll(".dcc-ptitle a").Select(a => a.TextContent.Trim()), Is.EqualTo(new[] { "← Roster" }), "nothing to drive before it is saved");
    }

    // ---- saving

    [Test]
    public async Task Saving_sends_the_fields_and_keeps_the_note() {
        var cut = await RenderAsync("roster/gp9");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Loco gp9"));

        Type(cut, "Name", "GP9 phase 2");
        Type(cut, "Add a tag", "diesel");
        Button(cut, "Add").Click();
        await SaveAsync(cut);

        var update = (ConfigEdit.Update)SentEdits().Single();
        Assert.That(update.Id, Is.EqualTo("gp9"));
        Assert.That(update.Item.GetRawText(), Is.EqualTo(Edits.Item(Gp9() with { Name = "GP9 phase 2", Tags = ["diesel"] }).GetRawText()));
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo("http://localhost/roster")), Wait);
    }

    [Test]
    public async Task The_decoder_is_saved_with_the_loco() {
        var cut = await RenderAsync("roster/gp9");

        Type(cut, "Decoder", "ESU LokSound 5");
        await SaveAsync(cut);

        Assert.That(Sent().Decoder, Is.EqualTo("ESU LokSound 5"));
    }

    [Test]
    public async Task A_picture_uploaded_elsewhere_is_not_changed_elsewhere_and_save_keeps_it() {
        var cut = await RenderAsync("roster/gp9");

        await ChangeElsewhereAsync(l => l with { Image = "images/locos/gp9-0a1b2c3d.png" });
        Type(cut, "Era", "1960s");
        await SaveAsync(cut);

        Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere"));
        Assert.That(Sent().Image, Is.EqualTo("images/locos/gp9-0a1b2c3d.png"), "the picture as the server has it now");
        Assert.That(Sent().Era, Is.EqualTo("1960s"));
    }

    [Test]
    public async Task A_name_changed_elsewhere_is_still_reported() {
        var cut = await RenderAsync("roster/gp9");

        await ChangeElsewhereAsync(l => l with { Name = "Renamed" });

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("This loco was changed elsewhere after you opened it.")), Wait);
    }

    [Test]
    public async Task The_long_address_box_shows_only_below_128() {
        var cut = await RenderAsync("add/locos");

        Type(cut, "DCC address", "42");
        Assert.That(Kind(cut, "Short").HasAttribute("disabled"), Is.False);
        Kind(cut, "Long").Change(true);
        Type(cut, "DCC address", "3204");
        Assert.That(Kind(cut, "Short").HasAttribute("disabled"), Is.True, "from 128 an address is long");
        Assert.That(Kind(cut, "Long").HasAttribute("checked"), Is.True);
        Type(cut, "Id", "new");
        await SaveAsync(cut);

        Assert.That((Sent().Address, Sent().Long), Is.EqualTo((3204, false)), "cleared when the address reached 128");
    }

    [Test]
    public async Task The_connection_offers_the_default_first_and_it_stores_none() {
        var cut = await RenderAsync("add/locos");

        Assert.That(Options(cut, "Runs through"), Is.EqualTo(new[] { "Default (sim)", "sim", "cab" }));
        Type(cut, "Id", "new");
        await SaveAsync(cut);

        Assert.That(Sent().Connection, Is.Null);
    }

    [Test]
    public async Task A_tag_already_there_is_not_added_twice() {
        var cut = await RenderAsync("roster/gp9");

        Type(cut, "Add a tag", "Diesel");
        Button(cut, "Add").Click();
        Type(cut, "Add a tag", "diesel");
        Field(cut, "Add a tag").KeyDown("Enter");
        Assert.That(cut.FindAll(".dcc-tag").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Diesel" }));

        Named(cut, "Remove tag Diesel").Click();
        Assert.That(cut.FindAll(".dcc-tag"), Is.Empty);
    }

    [Test]
    public async Task A_named_key_is_saved_with_the_loco() {
        var cut = await RenderAsync("roster/gp9");

        cut.Find("input[aria-label='Name of F1']").Input("Bell");
        await SaveAsync(cut);

        Assert.That(Sent().Functions!.Select(f => (f.Number, f.Label, f.Momentary)),
            Is.EqualTo(new[] { (0, "Headlight", false), (1, "Bell", false), (2, "Horn", true) }));
    }

    [Test]
    public async Task The_status_box_suggests_the_layouts_statuses_and_the_usual_ones() {
        var cut = await RenderAsync("roster/gp9");

        var list = Field(cut, "Status").GetAttribute("list");
        Assert.That(cut.FindAll($"datalist[id='{list}'] option").Select(o => o.GetAttribute("value")),
            Is.EquivalentTo(new[] { "In service", "In the shop", "Stored" }));
    }

    // ---- the picture

    [Test]
    public async Task A_too_big_picture_is_refused_before_upload() {
        var cut = await RenderAsync("roster/gp9");

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[5 * 1024 * 1024 + 1], "big.png", contentType: "image/png"));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("a picture must be 5 MB or less")), Wait);
        Assert.That(_control.Calls.Any(c => c.Method == "SetLocoImageAsync"), Is.False);
    }

    [Test]
    public async Task A_picture_is_uploaded_at_once() {
        var cut = await RenderAsync("roster/gp9");

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "gp9.png", contentType: "image/png"));

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "SetLocoImageAsync"), Is.True), Wait);
        var call = _control.Calls.Last(c => c.Method == "SetLocoImageAsync");
        Assert.That((call.Args[0], (byte[])call.Args[1]!, call.Args[2]), Is.EqualTo(("gp9", new byte[] { 1, 2, 3 }, "image/png")));
        Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.False, "apart from Save");
    }

    [Test]
    public async Task A_refused_upload_shows_the_servers_message() {
        _control.ServerError = new InvalidOperationException("the picture must be a PNG, JPEG, GIF or WebP image");
        var cut = await RenderAsync("roster/gp9");

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "gp9.bmp", contentType: "image/png"));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("the picture must be a PNG, JPEG, GIF or WebP image")), Wait);
    }

    [Test]
    public async Task A_saved_loco_without_a_picture_says_so_and_offers_to_remove_one_it_has() {
        var none = await RenderAsync("roster/gp9");
        Assert.That(none.Markup, Does.Contain("No picture"));

        await _ctx.DisposeComponentsAsync();
        _control.State = FakeControl.SnapshotOf(connections: Layout().Config.Connections, locos: [Gp9() with { Image = "images/locos/gp9-1.png" }]);
        _control.LocoImage = [1, 2, 3];
        var some = await RenderAsync("roster/gp9");
        some.WaitForAssertion(() => Assert.That(some.FindAll("img.dcc-loco-picture"), Has.Count.EqualTo(1)), Wait);
        Button(some, "Remove picture").Click();

        some.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "RemoveLocoImageAsync"), Is.True), Wait);
    }

    [Test]
    public async Task A_new_loco_says_to_save_before_adding_a_picture() {
        var cut = await RenderAsync("add/locos");

        Assert.That(cut.Markup, Does.Contain("Save the loco first to add a picture."));
        Assert.That(cut.FindComponents<InputFile>(), Is.Empty);
    }

    [Test]
    public async Task A_checker_refusal_shows_in_full() {
        const string refusal = "loco 'gp9': function label 'Horn' used twice";
        _control.EditReply = EditResult.Refused([refusal]);
        var cut = await RenderAsync("roster/gp9");

        await SaveAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain(refusal)), Wait);
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private async Task ChangeElsewhereAsync(Func<LocoConfig, LocoConfig> change) {
        var s = _control.State;
        _control.State = s with { Config = s.Config with { Locos = s.Config.Locos.Select(l => l.Id == "gp9" ? change(l) : l).ToList() } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "locos" }, []));
    }

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private LocoConfig Sent() => JsonSerializer.Deserialize<LocoConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a    => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e               => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    private static List<int> FunctionNumbers(IRenderedComponent<LocoItem> cut) =>
        cut.FindAll(".dcc-function").Select(row => int.Parse(Field(cut, row, "Number").GetAttribute("value")!)).ToList();

    private static bool HasLabel(IRenderedComponent<LocoItem> cut, string label) =>
        cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    private static IElement Field(IRenderedComponent<LocoItem> cut, string label) => Field(cut, cut.Find(".dcc-form"), label);

    private static IElement Field(IRenderedComponent<LocoItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static void Type(IRenderedComponent<LocoItem> cut, string label, string value) => Type(cut, cut.Find(".dcc-form"), label, value);

    private static void Type(IRenderedComponent<LocoItem> cut, IElement scope, string label, string value) {
        var input = Field(cut, scope, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static List<string> Options(IRenderedComponent<LocoItem> cut, string label) =>
        Field(cut, label).QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ToList();

    private static IElement Button(IRenderedComponent<LocoItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static IElement Named(IRenderedComponent<LocoItem> cut, string name) =>
        cut.FindAll("button").FirstOrDefault(b => b.GetAttribute("aria-label") == name) ?? throw new AssertionException($"no button named '{name}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<LocoItem> cut) {
        var save = Button(cut, "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    private async Task<IRenderedComponent<LocoItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[1]);
        return _ctx.Render<LocoItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }

    /// <summary>The Long or Short choice of Address kind.</summary>
    private static IElement Kind(IRenderedComponent<LocoItem> cut, string text) =>
        cut.FindAll("[role=radiogroup][aria-label='Address kind'] label").Single(l => l.TextContent.Trim() == text).QuerySelector("input")!;
}
