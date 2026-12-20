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
using DCCRailway.Service.Rules;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using Radzen.Blazor;

namespace DCCRailway.Web.Test;

/// <summary>The signal form, against the catalog's systems and rule books, and its "why" panel.</summary>
[TestFixture]
public class SignalFormTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Demo()) { Catalog = Catalog(), SignalList = [Explained()] };
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    // ---- heads

    [Test]
    public async Task Fill_heads_gives_one_lamp_outputs_head_per_catalog_head_with_blank_numbers() {
        var cut = await RenderAsync("add/signals");
        await ChooseAsync(cut, cut.Find(".dcc-form"), "Signal system", "demo");

        Button(cut, "Fill heads from the signal system").Click();

        var heads = cut.FindAll("fieldset.dcc-head");
        Assert.Multiple(() => {
            Assert.That(heads.Select(h => h.QuerySelector("legend")!.TextContent.Trim()), Is.EqualTo(new[] { "top", "bottom" }));
            Assert.That(Lamps(cut, heads[0]), Is.EqualTo(new[] { ("green", ""), ("yellow", ""), ("red", "") }));
            Assert.That(Lamps(cut, heads[1]), Is.EqualTo(new[] { ("red", ""), ("green", ""), ("yellow", "") }));
            Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() == "Fill heads from the signal system"), Is.False, "once there are heads");
        });
    }

    [Test]
    public async Task Filling_in_the_numbers_and_saving_sends_the_heads_of_the_demos_before_A() {
        var cut = await RenderAsync("add/signals");
        Type(cut, cut.Find(".dcc-form"), "Id", "S1");
        await ChooseAsync(cut, cut.Find(".dcc-form"), "Signal system", "demo");
        Button(cut, "Fill heads from the signal system").Click();
        var numbers = new Dictionary<string, int>[] {
            new() { ["red"] = 101, ["yellow"] = 102, ["green"] = 103 },
            new() { ["red"] = 104, ["yellow"] = 105, ["green"] = 106 }
        };
        for (var h = 0; h < 2; h++) {
            foreach (var row in cut.FindAll("fieldset.dcc-head")[h].QuerySelectorAll(".dcc-lamp-row").ToList()) {
                var colour = Field(cut, row, "Lamp colour").GetAttribute("value")!;
                Type(cut, row, "Output number", numbers[h][colour].ToString());
            }
        }

        await SaveAsync(cut);

        var mast = Sent<MastConfig>();
        var expected = Demo().Config.Signals.Single(s => s.Id == "before-A").Heads;
        Assert.That(mast.Heads.Select(Text), Is.EqualTo(expected.Select(Text)));
    }

    [Test]
    public async Task A_blank_lamp_number_is_left_out_of_the_item() {
        var cut = await RenderAsync("add/signals");
        Type(cut, cut.Find(".dcc-form"), "Id", "S1");
        await ChooseAsync(cut, cut.Find(".dcc-form"), "Signal system", "demo");
        Button(cut, "Fill heads from the signal system").Click();
        var top = cut.FindAll("fieldset.dcc-head")[0];
        Type(cut, top.QuerySelectorAll(".dcc-lamp-row")[0], "Output number", "7");

        await SaveAsync(cut);

        var mast = Sent<MastConfig>();
        Assert.That(mast.Heads[0].Lamps, Is.EqualTo(new Dictionary<string, int> { ["green"] = 7 }));
    }

    // ---- rules

    [Test]
    public async Task Choosing_turnout_signal_shows_its_five_slots_by_kind_and_the_turnout_slot_offers_only_turnouts() {
        var cut = await RenderAsync("add/signals");
        await ChooseAsync(cut, cut.Find(".dcc-form"), "Signal system", "demo");
        await ChooseAsync(cut, cut.Find(".dcc-form"), "Pattern", "turnout-signal");

        var slots = cut.FindAll(".dcc-slot-row label").Select(l => l.TextContent.Trim()).ToList();
        Assert.That(slots, Is.EqualTo(new[] { "next (block)", "turnout (turnout)", "diverging (block)", "nextSignal (signal)", "divSignal (signal)" }));
        Assert.That(Options(cut, "turnout (turnout)"), Is.EqualTo(new[] { "t1, Main crossover", "t2" }));
        Assert.That(Options(cut, "next (block)"), Is.EqualTo(new[] { "A, Block A", "B", "C", "D" }));
    }

    [Test]
    public async Task Switching_to_block_signal_drops_the_slots_it_does_not_have() {
        var cut = await RenderAsync("accessories/signals/A-end");

        await ChooseAsync(cut, cut.Find(".dcc-form"), "Pattern", "block-signal");
        await SaveAsync(cut);

        Assert.That(Sent<MastConfig>().Rules, Is.EqualTo(new Dictionary<string, string> {
            ["pattern"] = "block-signal", ["next"] = "B", ["nextSignal"] = "B-end"
        }));
    }

    [Test]
    public async Task None_sets_the_signal_by_hand_with_no_rules() {
        var cut = await RenderAsync("accessories/signals/A-end");

        await ChooseAsync(cut, cut.Find(".dcc-form"), "Pattern", "");
        await SaveAsync(cut);

        Assert.That(Sent<MastConfig>().Rules, Is.Null);
    }

    [Test]
    public async Task Changing_only_the_name_of_A_end_keeps_heads_rules_and_note_exactly() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-slot-row"), Has.Count.EqualTo(5)), Wait);

        Type(cut, cut.Find(".dcc-form"), "Name", "Renamed");
        await SaveAsync(cut);

        var update = (ConfigEdit.Update)SentEdits().Single();
        var expected = Demo().Config.Signals.Single(s => s.Id == "A-end") with { Name = "Renamed" };
        Assert.That(update.Item.GetRawText(), Is.EqualTo(Edits.Item(expected).GetRawText()));
    }

    [Test]
    public async Task Every_control_of_a_signal_with_heads_and_rules_has_a_visible_label() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-slot-row"), Has.Count.EqualTo(5)), Wait);

        foreach (var box in cut.FindAll("[role=combobox]")) {
            var by = box.GetAttribute("aria-labelledby");
            Assert.That(by is not null && cut.Find($"[id='{by}']").TextContent.Trim().Length > 0, Is.True, $"{box.OuterHtml} has a label");
        }
        foreach (var input in cut.FindAll("input:not([type=hidden]):not([aria-hidden=true])")) {
            var id = input.GetAttribute("id");
            var labelled = (id is not null && cut.FindAll($"label[for='{id}']").Count > 0) || input.Closest("label") is not null;
            Assert.That(labelled, Is.True, $"input {input.OuterHtml} has a label");
        }
    }

    // ---- the catalog

    [Test]
    public async Task A_system_the_catalog_does_not_have_stays_selected_as_not_found_and_is_kept() {
        var cut = await RenderAsync("accessories/signals/odd");

        cut.WaitForAssertion(() => Assert.That(ComboText(cut, "Signal system"), Is.EqualTo("mystery (not found)")), Wait);
        Type(cut, cut.Find(".dcc-form"), "Name", "Odd one");
        await SaveAsync(cut);

        Assert.That(Sent<MastConfig>().System, Is.EqualTo("mystery"));
    }

    [Test]
    public async Task Systems_are_shown_as_rule_book_or_signal_system_and_a_books_error_is_shown() {
        _control.Catalog = new SignalCatalog([.. Catalog().Systems, new SignalSystemInfo("broken", true, [], [], [], "line 2: this is not a rule")]);
        var cut = await RenderAsync("accessories/signals/A-end");

        cut.WaitForAssertion(() => Assert.That(Options(cut, "Signal system"), Is.EqualTo(new[] { "three-lamp (signal system)", "demo (rule book)", "broken (rule book)" })), Wait);
        await ChooseAsync(cut, cut.Find(".dcc-form"), "Signal system", "broken");

        Assert.That(cut.Markup, Does.Contain("line 2: this is not a rule"));
    }

    [Test]
    public async Task A_catalog_that_cannot_be_read_leaves_text_boxes_and_says_why_and_save_still_works() {
        _control.OnCall = m => m == nameof(FakeControl.SignalCatalogAsync) ? throw new HttpRequestException("the server did not answer") : Task.CompletedTask;
        var cut = await RenderAsync("accessories/signals/A-end");

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Signal systems could not be read: the server did not answer")), Wait);
        Assert.That(Field(cut, cut.Find(".dcc-form"), "Signal system").GetAttribute("value"), Is.EqualTo("demo"), "a text box");
        Type(cut, cut.Find(".dcc-form"), "Name", "Renamed");
        await SaveAsync(cut);

        Assert.That(Sent<MastConfig>(), Is.EqualTo(Demo().Config.Signals.Single(s => s.Id == "A-end") with { Name = "Renamed" }).Using<MastConfig>(SameJson));
    }

    [Test]
    public async Task The_catalog_is_read_again_on_a_config_change() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.SignalCatalogAsync)), Is.EqualTo(1)), Wait);

        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "signals" }, []));

        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.SignalCatalogAsync)), Is.EqualTo(2)), Wait);
    }

    // ---- why

    [Test]
    public async Task Why_shows_the_aspect_the_rule_and_the_slots() {
        _control.SignalList = [Explained() with { InStep = false }];
        var cut = await RenderAsync("accessories/signals/A-end");

        cut.WaitForAssertion(() => Assert.That(Why(cut).TextContent, Does.Contain("Rule book demo, pattern turnout-signal, line 12")), Wait);
        var why = Why(cut);
        Assert.Multiple(() => {
            Assert.That(why.QuerySelector("h2")!.TextContent, Is.EqualTo("Why it shows this"));
            Assert.That(why.QuerySelector(".dcc-why-aspect")!.TextContent.Trim(), Is.EqualTo("Approach, set by its rules, not yet sent to the signal"));
            Assert.That(why.QuerySelectorAll(".dcc-why-slots li").Select(l => l.TextContent), Is.EqualTo(new[] { "next = B occupied", "turnout = t1 normal" }));
        });
    }

    [Test]
    public async Task Why_says_when_no_rule_matched_and_shows_an_error_in_full() {
        _control.SignalList = [Explained() with { Held = true, Reason = new SignalReason("demo", "turnout-signal", null), Error = "slot 'next' names block 'Z', which does not exist" }];
        var cut = await RenderAsync("accessories/signals/A-end");

        cut.WaitForAssertion(() => Assert.That(Why(cut).TextContent, Does.Contain("No rule matched, so it shows the book's stop aspect")), Wait);
        Assert.Multiple(() => {
            Assert.That(Why(cut).QuerySelector(".dcc-why-aspect")!.TextContent.Trim(), Is.EqualTo("Approach, held by hand"));
            Assert.That(Why(cut).TextContent, Does.Contain("slot 'next' names block 'Z', which does not exist"));
        });
    }

    [Test]
    public async Task Why_is_not_shown_while_adding() {
        var cut = await RenderAsync("add/signals");

        Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-why"), Is.Empty);
            Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.Zero);
        });
    }

    [Test]
    public async Task A_state_change_of_the_signal_asks_again_and_another_signals_does_not() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(1)), Wait);

        await _control.RaiseAsync(new SignalStateChanged("before-A", "Stop", false, true));
        await _control.RaiseAsync(new SignalStateChanged("A-end", "Stop", false, true));

        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(2)), Wait);
        await Task.Delay(50);
        Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(2));
    }

    [Test]
    public async Task Two_wakes_during_one_request_ask_exactly_once_more() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(1)), Wait);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _control.OnCall = m => m == nameof(FakeControl.ExplainSignalAsync) ? gate.Task : Task.CompletedTask;

        await _control.RaiseAsync(new SignalStateChanged("A-end", "Stop", false, true));
        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(2)), Wait);
        await _control.RaiseAsync(new SignalStateChanged("A-end", "Clear", false, true));
        await _control.RaiseAsync(new SignalStateChanged("A-end", "Stop", false, true));
        await Task.Delay(50);
        Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(2), "one at a time");

        gate.SetResult();

        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(3)), Wait);
        await Task.Delay(50);
        Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(3), "exactly once more");
    }

    [Test]
    public async Task Hold_sets_the_aspect_chosen() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Why(cut).TextContent, Does.Contain("Approach")), Wait);

        await ChooseAsync(cut, Why(cut), "Hold at", "Stop");
        await cut.InvokeAsync(() => Button(cut, "Hold").Click());

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Where(c => c.Method == "SetSignalAsync").Select(c => (c.Args[0], c.Args[1])),
            Is.EqualTo(new[] { ((object?)"A-end", (object?)"Stop") })), Wait);
    }

    [Test]
    public async Task Release_to_its_rules_shows_while_held_and_releases() {
        _control.SignalList = [Explained() with { Held = true }];
        var cut = await RenderAsync("accessories/signals/A-end");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() == "Release to its rules"), Is.True), Wait);
        await cut.InvokeAsync(() => Button(cut, "Release to its rules").Click());

        cut.WaitForAssertion(() => Assert.That(Count("ReleaseSignalAsync"), Is.EqualTo(1)), Wait);
    }

    [Test]
    public async Task A_signals_page_says_what_it_protects_from_the_plan() {
        var cut = await RenderAsync("accessories/signals/A-end");

        Assert.That(cut.Find(".dcc-signal-plan .dcc-signal-where").TextContent.Trim(),
            Is.EqualTo("Not drawn on any panel. Draw it beside the track to work out what it protects."));
    }

    [Test]
    public async Task The_signal_form_links_to_signal_systems() {
        var cut = await RenderAsync("accessories/signals/A-end");

        Assert.That(cut.Find(".dcc-form").QuerySelectorAll("a").Single(a => a.TextContent.Trim() == "Signal systems").GetAttribute("href"), Is.EqualTo("signal-systems"));
    }

    [Test]
    public async Task A_saved_signal_offers_to_join_another_and_waits_for_unsaved_changes() {
        var cut = await RenderAsync("accessories/signals/A-end");
        Assert.That(cut.FindAll(".dcc-signal-join h2").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Join heads" }));
        var join = cut.Find(".dcc-signal-join button");
        Assert.That(join.HasAttribute("disabled"), Is.False);

        var note = cut.FindAll("label").First(l => l.TextContent.Trim() == "Note");
        cut.Find($"[id='{note.GetAttribute("for")}']").Input("changed");

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-signal-join button").HasAttribute("disabled"), Is.True), Wait);
    }

    [Test]
    public async Task After_a_join_the_form_has_the_joined_heads_and_no_changed_elsewhere_notice() {
        var cut = await RenderAsync("accessories/signals/A-end");
        var before = cut.FindAll("label").Count(l => l.TextContent.Trim() == "Head name");
        await cut.InvokeAsync(() => cut.Find(".dcc-signal-join button").Click());
        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;
        var joined = JsonSerializer.Deserialize<MastConfig>(((ConfigEdit.Update)edits[0]).Item.GetRawText(), ApiJson.Options)!;
        var removed = ((ConfigEdit.Remove)edits[1]).Id;

        var s = _control.State;
        _control.State = s with { Config = s.Config with { Signals = s.Config.Signals.Where(m => m.Id != removed).Select(m => m.Id == "A-end" ? joined : m).ToList() } };
        await _control.RaiseAsync(new ConfigChanged(new HashSet<string> { "signals" }, []));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("label").Count(l => l.TextContent.Trim() == "Head name"), Is.EqualTo(joined.Heads.Count)), Wait);
        Assert.Multiple(() => {
            Assert.That(joined.Heads.Count, Is.GreaterThan(before));
            Assert.That(cut.Markup, Does.Not.Contain("changed elsewhere after you opened it"));
        });
    }

    [Test]
    public async Task A_new_signal_has_no_join() {
        var cut = await RenderAsync("add/signals");

        Assert.That(cut.FindAll(".dcc-signal-join"), Is.Empty);
    }

    [Test]
    public async Task Release_is_not_offered_when_not_held() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Why(cut).TextContent, Does.Contain("Approach")), Wait);

        Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() == "Release to its rules"), Is.False);
    }

    [Test]
    public async Task A_failed_hold_shows_in_a_notification() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Why(cut).TextContent, Does.Contain("Approach")), Wait);
        _control.OnCall = m => m == "SetSignalAsync" ? throw new InvalidOperationException("no aspect called 'Stop'") : Task.CompletedTask;

        await cut.InvokeAsync(() => Button(cut, "Hold").Click());

        cut.WaitForAssertion(() => Assert.That(Notes().Select(n => n.Detail), Does.Contain("no aspect called 'Stop'")), Wait);
    }

    [Test]
    public async Task While_the_link_is_lost_why_says_not_known_and_asks_nothing() {
        var cut = await RenderAsync("accessories/signals/A-end");
        cut.WaitForAssertion(() => Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(1)), Wait);

        await _control.RaiseAsync(new ConnectionStateChanged(RailwayApiClient.ServerConnection, ConnectionState.Faulted, "server unavailable"));
        await _control.RaiseAsync(new SignalStateChanged("A-end", "Stop", false, true));

        cut.WaitForAssertion(() => Assert.That(Why(cut).QuerySelector(".dcc-why-aspect")!.TextContent.Trim(), Is.EqualTo("not known")), Wait);
        await Task.Delay(50);
        Assert.Multiple(() => {
            Assert.That(Count(nameof(FakeControl.ExplainSignalAsync)), Is.EqualTo(1));
            Assert.That(Why(cut).TextContent, Does.Not.Contain("Rule book demo"));
        });
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private List<NotificationMessage> Notes() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    private int Count(string method) => _control.Calls.Count(c => c.Method == method);

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private T Sent<T>() {
        var json = SentEdits().Last() switch {
            ConfigEdit.Add a    => a.Item,
            ConfigEdit.Update u => u.Item,
            var e               => throw new AssertionException(e.ToString())
        };
        return JsonSerializer.Deserialize<T>(json.GetRawText(), ApiJson.Options)!;
    }

    private static bool SameJson(MastConfig a, MastConfig b) => Edits.Same(a, b);

    /// <summary>A head as text, its lamps and aspects sorted, so dictionaries compare by content.</summary>
    private static string Text(HeadConfig h) =>
        $"{h.Name}|{h.Driver}|{h.Connection}|{h.Address}|{Map(h.Aspects)}|{Map(h.Lamps)}|{h.FlashPeriodMs}|{h.Style}";

    private static string Map(IReadOnlyDictionary<string, int>? d) =>
        d is null ? "null" : string.Join(",", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    private static IElement Why(IRenderedComponent<AccessoryItem> cut) => cut.Find(".dcc-why");

    private static List<(string, string)> Lamps(IRenderedComponent<AccessoryItem> cut, IElement head) =>
        head.QuerySelectorAll(".dcc-lamp-row")
            .Select(r => (Field(cut, r, "Lamp colour").GetAttribute("value") ?? "", Field(cut, r, "Output number").GetAttribute("value") ?? ""))
            .ToList();

    /// <summary>The control labelled <paramref name="label"/> inside <paramref name="scope"/>.</summary>
    private static IElement Field(IRenderedComponent<AccessoryItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static void Type(IRenderedComponent<AccessoryItem> cut, IElement scope, string label, string value) {
        var input = Field(cut, scope, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static RadzenDropDown<string> DropDown(IRenderedComponent<AccessoryItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.FindComponents<RadzenDropDown<string>>()
                  .Single(d => d.Find("[role=combobox]").GetAttribute("aria-labelledby") == l.GetAttribute("id")).Instance;
    }

    private static Task ChooseAsync(IRenderedComponent<AccessoryItem> cut, IElement scope, string label, string value) {
        var dropDown = DropDown(cut, scope, label);
        return cut.InvokeAsync(() => dropDown.ValueChanged.InvokeAsync(value));
    }

    /// <summary>The texts a drop-down offers, in order.</summary>
    private static List<string> Options(IRenderedComponent<AccessoryItem> cut, string label) {
        var l = cut.FindAll("label").First(e => e.TextContent.Trim() == label);
        var box = cut.FindAll("[role=combobox]").Single(b => b.GetAttribute("aria-labelledby") == l.GetAttribute("id"));
        return cut.FindAll($"[id='{box.GetAttribute("aria-controls")}'] li").Select(li => li.TextContent.Trim()).ToList();
    }

    /// <summary>The text a drop-down shows as chosen.</summary>
    private static string? ComboText(IRenderedComponent<AccessoryItem> cut, string label) {
        var l = cut.FindAll("label").First(e => e.TextContent.Trim() == label);
        return cut.FindAll("[role=combobox]").Single(b => b.GetAttribute("aria-labelledby") == l.GetAttribute("id")).GetAttribute("aria-label");
    }

    private static IElement Button(IRenderedComponent<AccessoryItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<AccessoryItem> cut) {
        var save = Button(cut, "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    private async Task<IRenderedComponent<AccessoryItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var kind = parts[1];
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[2]);
        return _ctx.Render<AccessoryItem>(p => {
            p.Add(c => c.Kind, kind);
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private static SignalExplanation Explained() =>
        new("A-end", "Approach", false, true, new SignalReason("demo", "turnout-signal", 12),
            new Dictionary<string, string> { ["next"] = "B = occupied", ["turnout"] = "t1 = normal" });

    /// <summary>The demo's catalog: a signal system (three-lamp) then the demo rule book.</summary>
    private static SignalCatalog Catalog() => new([
        new SignalSystemInfo("three-lamp", false, ["Clear", "Stop"], [new HeadInfo("head1", ["green", "red"])], []),
        new SignalSystemInfo("demo", true, ["Clear", "Approach", "Medium to Clear", "Medium to Approach", "Stop"],
            [new HeadInfo("top", ["green", "yellow", "red"]), new HeadInfo("bottom", ["red", "green", "yellow"])],
            [
                new PatternInfo("block-signal", [new SlotInfo("next", "block"), new SlotInfo("nextSignal", "signal")]),
                new PatternInfo("turnout-signal", [
                    new SlotInfo("next", "block"), new SlotInfo("turnout", "turnout"), new SlotInfo("diverging", "block"),
                    new SlotInfo("nextSignal", "signal"), new SlotInfo("divSignal", "signal")
                ])
            ])
    ]);

    private static HeadConfig Lamps(string name, int first) =>
        new(name, "lamp-outputs", "sim", null, null, new Dictionary<string, int> { ["red"] = first, ["yellow"] = first + 1, ["green"] = first + 2 });

    /// <summary>The demo's signals before-A and A-end (with a note), one on a system the catalog lacks, and its blocks and turnouts.</summary>
    private static RailwaySnapshot Demo() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        TurnoutConfig[] turnouts = [new("t1", "sim", 1) { Name = "Main crossover" }, new("t2", "sim", 2)];
        BlockConfig[] blocks = [new("A", []) { Name = "Block A" }, new("B", []), new("C", []), new("D", [])];
        MastConfig[] signals = [
            new("before-A", "demo", [Lamps("top", 101), Lamps("bottom", 104)],
                new Dictionary<string, string> { ["pattern"] = "block-signal", ["next"] = "A", ["nextSignal"] = "A-end" }) { Area = "Main line" },
            new("A-end", "demo", [Lamps("top", 111), Lamps("bottom", 114)],
                new Dictionary<string, string> {
                    ["pattern"] = "turnout-signal", ["next"] = "B", ["turnout"] = "t1", ["diverging"] = "C", ["nextSignal"] = "B-end", ["divSignal"] = "C-end"
                }) { Area = "Main line", Note = "at the end of A" },
            new("odd", "mystery", [new HeadConfig("h", "aspect-decoder", "sim", 40, new Dictionary<string, int> { ["Stop"] = 0 }, null)])
        ];
        var snapshot = FakeControl.SnapshotOf(connections: connections, turnouts: turnouts);
        return snapshot with {
            Config = snapshot.Config with { Blocks = blocks, Signals = signals },
            Signals = signals.Select(s => new SignalSnapshot(s.Id, s.System, "Stop", false, true)).ToList()
        };
    }
}
