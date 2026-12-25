using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The item page: add, edit, rename and remove turnouts, lights, sensors and blocks.</summary>
[TestFixture]
public class AccessoryFormTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Demo());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    // The kinds this task covers, each with an item of the demo layout that has every optional field set.
    private static readonly object[] Kinds = [
        new object[] { "turnouts", "t1", "turnout", ConfigKind.Turnouts },
        new object[] { "lights", "lt1", "light", ConfigKind.Lights },
        new object[] { "sensors", "sb", "sensor", ConfigKind.Sensors },
        new object[] { "blocks", "b1", "block", ConfigKind.Blocks }
    ];

    // ---- the frame (R5, prototype §2d)

    [Test]
    public async Task The_item_page_has_its_sections_title_and_the_buttons_of_the_prototype() {
        var cut = await RenderAsync("accessories/turnouts/t1");

        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-ptitle h1").TextContent, Is.EqualTo("Turnout t1"));
            Assert.That(cut.Find(".dcc-ptitle .dcc-tile").ClassList, Does.Contain("dcc-tile--accessories"), "the Accessories tile");
            var buttons = cut.FindAll(".dcc-form-buttons > button").Select(b => (b.TextContent.Trim(), b.ClassName)).ToList();
            Assert.That(buttons, Is.EqualTo(new[] {
                ("Save", "dcc-b dcc-b--primary"), ("Cancel", "dcc-b"), ("Remove turnout", "dcc-b dcc-b--danger")
            }));
            Assert.That(cut.Find(".dcc-form-buttons > .dcc-form-gap + button").TextContent.Trim(), Is.EqualTo("Remove turnout"), "Remove at the right");
        });
    }

    [Test]
    public async Task A_missing_item_says_so_under_the_title() {
        var cut = await RenderAsync("accessories/turnouts/nope");

        Assert.That(cut.Find(".dcc-ptitle h1").TextContent, Is.EqualTo("Turnout nope"));
        Assert.That(cut.Find(".dcc-notice").TextContent.Trim(), Is.EqualTo("There is no turnout nope on this layout."));
    }

    // ---- edit

    [TestCaseSource(nameof(Kinds))]
    public async Task Changing_only_the_name_sends_one_update_with_every_other_field_kept(string slug, string id, string noun, ConfigKind kind) {
        var cut = await RenderAsync($"accessories/{slug}/{id}?return=%2Faccessories%2F{slug}%3Farea%3DYard");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo($"{Cap(noun)} {id}"));

        Type(cut, "Name", "Renamed");
        await SaveAsync(cut);

        var edits = SentEdits();
        Assert.That(edits, Has.Count.EqualTo(1));
        var update = edits[0] as ConfigEdit.Update;
        Assert.That(update, Is.Not.Null, "an update");
        Assert.Multiple(() => {
            Assert.That(update!.Kind, Is.EqualTo(kind));
            Assert.That(update.Id, Is.EqualTo(id));
            Assert.That(update.Item.GetRawText(), Is.EqualTo(Expected(kind, id, "Renamed").GetRawText()), "every other field kept, the note included");
        });
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo($"http://localhost/accessories/{slug}?area=Yard")), Wait);
        Assert.That(Notes().Select(n => n.Summary), Is.EqualTo(new[] { $"{Cap(noun)} {id} saved" }));
    }

    [TestCaseSource(nameof(Kinds))]
    public async Task Changing_the_id_sends_a_rename_and_an_update_in_one_call(string slug, string id, string noun, ConfigKind kind) {
        var cut = await RenderAsync($"accessories/{slug}/{id}");

        Type(cut, "Id", "x1");
        await SaveAsync(cut);

        Assert.That(_control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(1));
        var edits = SentEdits();
        Assert.Multiple(() => {
            Assert.That(edits, Has.Count.EqualTo(2));
            Assert.That(edits[0], Is.EqualTo(new ConfigEdit.Rename(kind, id, "x1")));
            Assert.That(edits[1], Is.InstanceOf<ConfigEdit.Update>());
            Assert.That(((ConfigEdit.Update)edits[1]).Id, Is.EqualTo("x1"));
        });
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo($"http://localhost/accessories/{slug}"), "with no return, the kind's list"), Wait);
    }

    [TestCaseSource(nameof(Kinds))]
    public async Task A_refused_save_shows_the_items_messages_and_the_others_in_full_and_keeps_the_typing(string slug, string id, string noun, ConfigKind kind) {
        const string mine = "the address is used twice, which the command station cannot tell apart; pick another address";
        const string other = "route Z names a turnout that does not exist; add the turnout or change the route";
        _control.EditReply = EditResult.Refused([new ConfigMessage(mine, slug, id), new ConfigMessage(other, "routes", "Z")]);
        var cut = await RenderAsync($"accessories/{slug}/{id}");

        Type(cut, "Name", "Renamed");
        await SaveAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role=alert]"), Has.Count.EqualTo(1)), Wait);
        var alert = cut.Find("[role=alert]");
        Assert.Multiple(() => {
            Assert.That(alert.QuerySelector("h2")!.TextContent, Is.EqualTo("Not saved"));
            Assert.That(alert.QuerySelectorAll(".dcc-checker-mine li").Select(e => e.TextContent), Is.EqualTo(new[] { mine }));
            Assert.That(alert.QuerySelector("h3")!.TextContent, Is.EqualTo("Other problems in the layout"));
            Assert.That(alert.QuerySelectorAll(".dcc-checker-others li").Select(e => e.TextContent), Is.EqualTo(new[] { other }));
            Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Renamed"), "the typing is kept");
            Assert.That(Nav.Uri, Does.EndWith($"accessories/{slug}/{id}"), "the page stays");
            Assert.That(Notes(), Is.Empty, "nothing says saved");
        });
    }

    [TestCaseSource(nameof(Kinds))]
    public async Task A_blank_id_disables_save_saying_an_id_is_needed(string slug, string id, string noun, ConfigKind kind) {
        var cut = await RenderAsync($"accessories/{slug}/{id}");

        Type(cut, "Id", "  ");

        AssertSaveDisabled(cut, "An id is needed");
    }

    [TestCaseSource(nameof(Kinds))]
    public async Task While_the_link_is_lost_save_is_disabled_the_typing_kept_and_it_comes_back(string slug, string id, string noun, ConfigKind kind) {
        var cut = await RenderAsync($"accessories/{slug}/{id}");
        Type(cut, "Name", "Renamed");

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        cut.WaitForAssertion(() => AssertSaveDisabled(cut, "Not connected to the server"), Wait);
        Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Renamed"));

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Connected, null));
        cut.WaitForAssertion(() => Assert.That(SaveButton(cut).HasAttribute("disabled"), Is.False), Wait);
        Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Renamed"));
    }

    // ---- remove

    [Test]
    public async Task Remove_names_the_uses_and_confirm_sends_one_remove() {
        var cut = await RenderAsync("accessories/turnouts/t1");

        Button(cut, "Remove turnout").Click();

        var bar = cut.Find(".dcc-confirm-bar");
        Assert.Multiple(() => {
            Assert.That(bar.QuerySelector(".dcc-confirm-question")!.TextContent, Is.EqualTo("Remove turnout t1?"));
            Assert.That(bar.TextContent, Does.Contain(
                "It is used by route A-to-B, signal A-end. The layout check will refuse this until those are changed."));
            Assert.That(bar.QuerySelector(".dcc-confirm-yes")!.TextContent, Is.EqualTo("Remove turnout"));
        });

        await cut.InvokeAsync(() => bar.QuerySelector(".dcc-confirm-yes")!.Click());

        cut.WaitForAssertion(() => Assert.That(SentEdits(), Is.EqualTo(new ConfigEdit[] { new ConfigEdit.Remove(ConfigKind.Turnouts, "t1") })), Wait);
        cut.WaitForAssertion(() => Assert.That(Notes().Select(n => n.Summary), Is.EqualTo(new[] { "Turnout t1 removed" })), Wait);
    }

    [TestCaseSource(nameof(Kinds))]
    public async Task Remove_then_cancel_sends_nothing(string slug, string id, string noun, ConfigKind kind) {
        var cut = await RenderAsync($"accessories/{slug}/{id}");

        Button(cut, $"Remove {noun}").Click();
        Assert.That(cut.Find(".dcc-confirm-question").TextContent, Is.EqualTo($"Remove {noun} {id}?"));
        cut.Find(".dcc-confirm-no").Click();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-confirm-bar"), Is.Empty);
            Assert.That(_control.Calls.Where(c => c.Method == "EditAsync"), Is.Empty);
        });
    }

    [Test]
    public async Task A_refused_remove_shows_the_checkers_message() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("route A-to-B names turnout t1, which does not exist", "routes", "A-to-B")]);
        var cut = await RenderAsync("accessories/turnouts/t1");

        Button(cut, "Remove turnout").Click();
        await cut.InvokeAsync(() => cut.Find(".dcc-confirm-yes").Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert]").TextContent,
            Does.Contain("route A-to-B names turnout t1, which does not exist")), Wait);
        Assert.That(Notes(), Is.Empty);
    }

    // ---- changed elsewhere

    [Test]
    public async Task A_change_elsewhere_shows_the_notice_and_load_the_new_version_replaces_the_fields() {
        var cut = await RenderAsync("accessories/turnouts/t1");
        Type(cut, "Note", "mine");

        var s = _control.State;
        _control.State = s with {
            Config = s.Config with { Turnouts = s.Config.Turnouts.Select(t => t.Id == "t1" ? t with { Name = "Changed elsewhere" } : t).ToList() }
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("This turnout was changed elsewhere after you opened it.")), Wait);
        Assert.That(Field(cut, "Note").GetAttribute("value"), Is.EqualTo("mine"), "the typing is kept");

        Button(cut, "Load the new version").Click();

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere after you opened it"));
            Assert.That(Field(cut, "Name").GetAttribute("value"), Is.EqualTo("Changed elsewhere"));
            Assert.That(Field(cut, "Note").GetAttribute("value"), Is.EqualTo("the main crossover"));
        });
    }

    [Test]
    public async Task Keep_mine_hides_the_notice_and_keeps_the_typing() {
        var cut = await RenderAsync("accessories/turnouts/t1");
        Type(cut, "Note", "mine");
        var s = _control.State;
        _control.State = s with {
            Config = s.Config with { Turnouts = s.Config.Turnouts.Select(t => t.Id == "t1" ? t with { Name = "Changed elsewhere" } : t).ToList() }
        };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("changed elsewhere after you opened it")), Wait);

        Button(cut, "Keep mine").Click();

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere after you opened it"));
            Assert.That(Field(cut, "Note").GetAttribute("value"), Is.EqualTo("mine"));
        });
    }

    [Test]
    public async Task A_removal_elsewhere_says_saving_adds_it_again_and_save_sends_an_add() {
        var cut = await RenderAsync("accessories/turnouts/t2");
        var s = _control.State;
        _control.State = s with { Config = s.Config with { Turnouts = s.Config.Turnouts.Where(t => t.Id != "t2").ToList() } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("This turnout was removed elsewhere. Saving adds it again.")), Wait);
        await SaveAsync(cut);

        Assert.That(SentEdits().Single(), Is.InstanceOf<ConfigEdit.Add>());
    }

    [Test]
    public async Task A_removal_during_a_save_that_then_fails_is_shown_once_the_save_ends() {
        var cut = await RenderAsync("accessories/turnouts/t2");
        Type(cut, "Note", "mine");
        var release = new TaskCompletionSource();
        _control.OnCall = async name => {
            if (name != nameof(FakeControl.EditAsync)) return;
            await release.Task;
            throw new TimeoutException("the server did not answer in time");
        };
        SaveButton(cut).Click();
        cut.WaitForAssertion(() => Assert.That(SaveButton(cut).TextContent, Is.EqualTo("Save")), Wait);

        // Removed elsewhere while the save is out: the change arrives while the form is busy.
        var s = _control.State;
        _control.State = s with { Config = s.Config with { Turnouts = s.Config.Turnouts.Where(t => t.Id != "t2").ToList() } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "turnouts" }, []));
        await cut.InvokeAsync(() => release.SetResult());

        cut.WaitForState(() => cut.Markup.Contains("This turnout was removed elsewhere. Saving adds it again.", StringComparison.Ordinal), Wait);
        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("the server did not answer in time"));
            Assert.That(Field(cut, "Note").GetAttribute("value"), Is.EqualTo("mine"), "the typing is kept");
        });
    }

    // ---- missing

    [Test]
    public async Task An_id_not_on_the_layout_says_so_and_shows_no_form() {
        var cut = await RenderAsync("accessories/turnouts/t9?return=%2Faccessories%2Fturnouts");

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("There is no turnout t9 on this layout."));
            Assert.That(cut.FindAll("input"), Is.Empty);
            Assert.That(cut.FindAll("button").Where(b => b.TextContent.Trim() == "Save"), Is.Empty);
            Assert.That(cut.FindAll("a").Any(a => a.GetAttribute("href") == "/accessories/turnouts"), Is.True, "a link back");
        });
    }

    // ---- add

    [Test]
    public async Task Adding_a_turnout_starts_from_the_defaults_and_sends_one_add() {
        var cut = await RenderAsync("add/turnouts");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a turnout"));
        Assert.That(cut.FindAll("button").Where(b => b.TextContent.Trim() == "Remove turnout"), Is.Empty, "nothing to remove");
        AssertSaveDisabled(cut, "An id is needed");

        Type(cut, "Id", "t5");
        await SaveAsync(cut);

        Assert.That(SentEdits().Single(), Is.InstanceOf<ConfigEdit.Add>().With.Property("Kind").EqualTo(ConfigKind.Turnouts));
        Assert.That(Item(SentEdits()[0]), Is.EqualTo(Edits.Item(new TurnoutConfig("t5", "sim", 1, "normal", FeedbackSettleMs: 500)).GetRawText()));
        cut.WaitForAssertion(() => Assert.That(Notes().Select(n => n.Summary), Is.EqualTo(new[] { "Turnout t5 added" })), Wait);
    }

    [Test]
    public async Task A_sensor_can_have_its_own_words() {
        var sensor = await RenderAsync("add/sensors");
        Type(sensor, "Id", "s9");
        Type(sensor, "Number", "7");
        var words = Field(sensor, "Words");
        Assert.That(words.QuerySelectorAll("option").Select(o => o.TextContent.Trim()),
            Is.EqualTo(new[] { "The style's", "On / Off", "Occupied / Free", "Active / Inactive", "High / Low" }));
        words.Change("high-low");
        await SaveAsync(sensor);
        Assert.That(Item(SentEdits()[0]), Is.EqualTo(Edits.Item(new SensorConfig("s9", "sim", 7, null) { Words = "high-low" }).GetRawText()));
    }

    [Test]
    public async Task Adding_a_light_a_sensor_and_a_block_start_from_their_defaults() {
        var light = await RenderAsync("add/lights");
        Type(light, "Id", "lt9");
        await SaveAsync(light);
        Assert.That(Item(SentEdits()[0]), Is.EqualTo(Edits.Item(new LightConfig("lt9", "sim", 1)).GetRawText()));

        await _ctx.DisposeComponentsAsync();
        var sensor = await RenderAsync("add/sensors");
        Type(sensor, "Id", "s9");
        Type(sensor, "Number", "7");
        await SaveAsync(sensor);
        Assert.That(Item(SentEdits()[0]), Is.EqualTo(Edits.Item(new SensorConfig("s9", "sim", 7, null)).GetRawText()));

        await _ctx.DisposeComponentsAsync();
        var block = await RenderAsync("add/blocks");
        Type(block, "Id", "b9");
        await SaveAsync(block);
        Assert.That(Item(SentEdits()[0]), Is.EqualTo(Edits.Item(new BlockConfig("b9", [])).GetRawText()));
    }

    [Test]
    public async Task A_blank_optional_text_is_saved_as_absent() {
        var cut = await RenderAsync("accessories/turnouts/t1");

        Type(cut, "Name", "");
        Type(cut, "Note", "   ");
        await SaveAsync(cut);

        var item = JsonDocument.Parse(Item(SentEdits()[0])).RootElement;
        Assert.Multiple(() => {
            Assert.That(item.TryGetProperty("name", out _), Is.False);
            Assert.That(item.TryGetProperty("note", out _), Is.False);
        });
    }

    [Test]
    public async Task A_block_saves_the_sensors_ticked() {
        var cut = await RenderAsync("accessories/blocks/b1");

        Tick(cut, "sb", false);
        Tick(cut, "sa2", true);
        await SaveAsync(cut);

        var block = JsonSerializer.Deserialize<BlockConfig>(Item(SentEdits()[0]), ApiJson.Options)!;
        Assert.That(block.Sensors, Is.EqualTo(new[] { "sa", "sa2" }));
    }

    [Test]
    public async Task Every_input_has_a_visible_label() {
        foreach (var address in new[] { "accessories/turnouts/t1", "accessories/lights/lt1", "accessories/sensors/sb", "accessories/blocks/b1", "accessories/signals/A-end" }) {
            var cut = await RenderAsync(address);
            foreach (var box in cut.FindAll("[role=combobox]")) {
                var by = box.GetAttribute("aria-labelledby");
                Assert.That(by is not null && cut.Find($"[id='{by}']").TextContent.Trim().Length > 0, Is.True, $"{address}: {box.OuterHtml} has a label");
            }
            // A drop-down's own text box is hidden from everyone: its combobox (above) is what is labelled.
            foreach (var input in cut.FindAll("input:not([type=hidden]):not([aria-hidden=true])")) {
                var id = input.GetAttribute("id");
                var labelled = (id is not null && cut.FindAll($"label[for='{id}']").Count > 0) || input.Closest("label") is not null;
                Assert.That(labelled, Is.True, $"{address}: input {input.OuterHtml} has a label");
            }
            await _ctx.DisposeComponentsAsync();
        }
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private List<NotificationMessage> Notes() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    private static string Cap(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private IReadOnlyList<ConfigEdit> SentEdits() =>
        (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private static string Item(ConfigEdit e) => e switch {
        ConfigEdit.Add a    => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        _                   => throw new ArgumentException(e.ToString())
    };


    /// <summary>The demo item of <paramref name="kind"/> named <paramref name="id"/>, with its name changed.</summary>
    private static JsonElement Expected(ConfigKind kind, string id, string name) {
        var c = Demo().Config;
        return kind switch {
            ConfigKind.Turnouts => Edits.Item(c.Turnouts.Single(t => t.Id == id) with { Name = name }),
            ConfigKind.Lights   => Edits.Item(c.Lights.Single(t => t.Id == id) with { Name = name }),
            ConfigKind.Sensors  => Edits.Item(c.Sensors.Single(t => t.Id == id) with { Name = name }),
            ConfigKind.Blocks   => Edits.Item(c.Blocks.Single(t => t.Id == id) with { Name = name }),
            _                   => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    /// <summary>The input labelled <paramref name="label"/>.</summary>
    private static IElement Field(IRenderedComponent<AccessoryItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        if (l.GetAttribute("for") is { Length: > 0 } id) return cut.Find($"[id='{id}']");
        return l.QuerySelector("input, textarea") ?? throw new AssertionException($"label '{label}' labels nothing");
    }

    private static void Type(IRenderedComponent<AccessoryItem> cut, string label, string value) {
        var input = Field(cut, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static void Tick(IRenderedComponent<AccessoryItem> cut, string sensor, bool on) {
        var label = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == sensor || e.TextContent.Trim().StartsWith(sensor + ",", StringComparison.Ordinal))
                    ?? throw new AssertionException($"no sensor '{sensor}' in {cut.Markup}");
        var box = cut.Find($"[id='{label.GetAttribute("for")}']");
        var ticked = box.GetAttribute("aria-checked") == "true" || box.HasAttribute("checked");
        if (ticked == on) return;
        try {
            box.Change(on);
        } catch (MissingEventHandlerException) {
            box.Click();
        }
    }

    private static IElement Button(IRenderedComponent<AccessoryItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static IElement SaveButton(IRenderedComponent<AccessoryItem> cut) => Button(cut, "Save");

    private static void AssertSaveDisabled(IRenderedComponent<AccessoryItem> cut, string reason) {
        var save = SaveButton(cut);
        Assert.That(save.HasAttribute("disabled"), Is.True, "Save is disabled");
        var describedBy = save.GetAttribute("aria-describedby");
        Assert.That(describedBy, Is.Not.Null.And.Not.Empty, "the reason is linked to the button");
        Assert.That(cut.Find($"[id='{describedBy}']").TextContent.Trim(), Is.EqualTo(reason));
    }

    private static async Task SaveAsync(IRenderedComponent<AccessoryItem> cut) {
        var save = SaveButton(cut);
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    /// <summary>
    /// Renders the item page at <paramref name="address"/> as the router would: <c>accessories/{kind}/{id}</c> or
    /// <c>add/{kind}</c>, the path parameters given to the page, the query read by the fake navigation.
    /// </summary>
    [Test]
    public async Task An_unknown_kind_says_so_rather_than_open_a_turnout() {
        var cut = await RenderAsync("add/gizmos");
        Assert.Multiple(() => {
            Assert.That(cut.Find(".dcc-section-empty").TextContent, Is.EqualTo("There is no kind of accessory called \"gizmos\"."));
            Assert.That(cut.Find(".dcc-section-empty + a").GetAttribute("href"), Is.EqualTo("/accessories"));
            Assert.That(cut.FindAll("form"), Is.Empty);
        });
    }

    private async Task<IRenderedComponent<AccessoryItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        string kind;
        string? id = null;
        if (parts[0] == "add") {
            kind = parts[1];
        } else {
            kind = parts[1];
            id = Uri.UnescapeDataString(parts[2]);
        }
        return _ctx.Render<AccessoryItem>(p => {
            p.Add(c => c.Kind, kind);
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }

    /// <summary>
    /// A layout with one connection (sim), turnouts t1 (every field set; used by a route and a signal) and t2, lights lt1
    /// (every field set) and lt2, sensors sa (by number), sb (by AIU, every field set) and sa2, and block b1 (sa, sb).
    /// </summary>
    private static RailwaySnapshot Demo() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" }, new ConnectionConfig { Id = "nce", Plugin = "Simulator" } };
        TurnoutConfig[] turnouts = [
            new("t1", "sim", 1, "thrown", "sa", FeedbackInvert: true, FeedbackSettleMs: 250) { Name = "Main crossover", Area = "Main line", Note = "the main crossover" },
            new("t2", "sim", 2) { Area = "Yard" }
        ];
        LightConfig[] lights = [new("lt1", "nce", 20, Invert: true) { Name = "Platform", Area = "Yard", Note = "lamp" }, new("lt2", "sim", 21)];
        SensorConfig[] sensors = [
            new("sa", "sim", 3, null) { Area = "Main line" },
            new("sb", "nce", null, "2:5", "detector") { Name = "Yard throat", Area = "Yard", Note = "under the bridge" },
            new("sa2", "sim", 4, null)
        ];
        BlockConfig[] blocks = [new("b1", ["sa", "sb"]) { Name = "Up loop", Area = "Main line", Note = "long" }];
        MastConfig[] signals = [
            new("A-end", "demo", [], Rules: new Dictionary<string, string> { ["pattern"] = "turnout-signal", ["turnout"] = "t1", ["next"] = "b1" }) { Area = "Main line" }
        ];
        RouteConfig[] routes = [new("A-to-B", [new RouteTurnout("t1", "normal")]) { Area = "Main line" }];
        var snapshot = FakeControl.SnapshotOf(connections: connections, turnouts: turnouts, lights: lights);
        return snapshot with {
            Config = snapshot.Config with { Sensors = sensors, Blocks = blocks, Signals = signals, Routes = routes }
        };
    }
}
