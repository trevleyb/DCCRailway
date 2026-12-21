using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using Radzen.Blazor;

namespace DCCRailway.Web.Test;

/// <summary>The route page: a route's fields and its steps, in the order the server sets them.</summary>
[TestFixture]
public class RouteFormTests {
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

    [Test]
    public async Task Changing_only_the_to_keeps_the_steps_step_time_group_and_note_exactly() {
        var cut = await RenderAsync("routes/A-to-B");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Route A-to-B"));

        Type(cut, cut.Find(".dcc-form"), "To", "Platform 2");
        await SaveAsync(cut);

        var update = (ConfigEdit.Update)SentEdits().Single();
        Assert.That(update.Item.GetRawText(), Is.EqualTo(Edits.Item(AToB() with { To = "Platform 2" }).GetRawText()));
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo("http://localhost/routes"), "with no return, the routes list"), Wait);
        Assert.That(Notes().Select(n => n.Summary), Is.EqualTo(new[] { "Route A-to-B saved" }));
    }

    [Test]
    public async Task The_steps_are_numbered_rows_in_order() {
        var cut = await RenderAsync("routes/A-to-B");

        Assert.That(Steps(cut), Is.EqualTo(new[] { "1 t1 normal", "2 t2 thrown", "3 t3 normal" }));
    }

    [Test]
    public async Task Move_step_2_up_swaps_steps_1_and_2_and_the_ends_cannot_move_out() {
        var cut = await RenderAsync("routes/A-to-B");
        Assert.Multiple(() => {
            Assert.That(Named(cut, "Move step 1 up").HasAttribute("disabled"), Is.True);
            Assert.That(Named(cut, "Move step 3 down").HasAttribute("disabled"), Is.True);
            Assert.That(Named(cut, "Move step 2 up").HasAttribute("disabled"), Is.False);
            Assert.That(Named(cut, "Move step 2 up").TextContent.Trim(), Is.EqualTo("Up"));
        });

        Named(cut, "Move step 2 up").Click();
        Assert.That(Steps(cut), Is.EqualTo(new[] { "1 t2 thrown", "2 t1 normal", "3 t3 normal" }));
        Named(cut, "Move step 2 down").Click();
        Assert.That(Steps(cut), Is.EqualTo(new[] { "1 t2 thrown", "2 t3 normal", "3 t1 normal" }));
        await SaveAsync(cut);

        Assert.That(Sent().Turnouts, Is.EqualTo(new[] { new RouteTurnout("t2", "thrown"), new RouteTurnout("t3", "normal"), new RouteTurnout("t1", "normal") }));
    }

    [Test]
    public async Task Remove_drops_the_row_and_add_a_step_appends_the_first_unused_turnout_at_normal() {
        var cut = await RenderAsync("routes/A-to-B");

        Named(cut, "Remove step 1").Click();
        Button(cut, "Add a step").Click();
        Assert.That(Steps(cut), Is.EqualTo(new[] { "1 t2 thrown", "2 t3 normal", "3 t1 normal" }), "t1 is the first not in the route");
        Button(cut, "Add a step").Click();
        Assert.That(Steps(cut)[3], Is.EqualTo("4 t4 normal"));
        await SaveAsync(cut);

        Assert.That(Sent().Turnouts.Select(t => t.Turnout), Is.EqualTo(new[] { "t2", "t3", "t1", "t4" }));
    }

    [Test]
    public async Task A_step_can_change_its_turnout_and_position_and_a_turnout_already_used_is_still_offered() {
        var cut = await RenderAsync("routes/A-to-B");
        var row = cut.FindAll(".dcc-step")[2];

        Assert.That(Options(cut, row, "Turnout"), Is.EqualTo(new[] { "t1, Main crossover", "t2", "t3", "t4" }));
        await ChooseAsync(cut, cut.FindAll(".dcc-step")[2], "Turnout", "t1");
        await ChooseAsync(cut, cut.FindAll(".dcc-step")[2], "Position", "thrown");
        await SaveAsync(cut);

        Assert.That(Sent().Turnouts[2], Is.EqualTo(new RouteTurnout("t1", "thrown")));
    }

    [Test]
    public async Task A_blank_step_time_is_saved_absent_and_0_as_0() {
        var cut = await RenderAsync("routes/A-to-B");
        Assert.That(cut.Markup, Does.Contain("Blank uses the layout's 250 ms"));

        Type(cut, cut.Find(".dcc-form"), "Step time (ms)", "");
        await SaveAsync(cut);
        Assert.That(JsonDocument.Parse(ItemText()).RootElement.TryGetProperty("stepMs", out _), Is.False);

        await _ctx.DisposeComponentsAsync();
        var again = await RenderAsync("routes/A-to-B");
        Type(again, again.Find(".dcc-form"), "Step time (ms)", "0");
        await SaveAsync(again);
        Assert.That(Sent().StepMs, Is.EqualTo(0));
    }

    [Test]
    public async Task A_refusal_shows_under_not_saved() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("route 'A-to-B': has no turnouts", "routes", "A-to-B")]);
        var cut = await RenderAsync("routes/A-to-B");

        await SaveAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role=alert] .dcc-checker-mine").TextContent, Does.Contain("route 'A-to-B': has no turnouts")), Wait);
        Assert.That(cut.Find("[role=alert] h2").TextContent, Is.EqualTo("Not saved"));
    }

    [Test]
    public async Task Adding_sends_one_add() {
        var cut = await RenderAsync("add/routes");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a route"));

        Type(cut, cut.Find(".dcc-form"), "Id", "new");
        Button(cut, "Add a step").Click();
        await SaveAsync(cut);

        var add = (ConfigEdit.Add)SentEdits().Single();
        Assert.That(add.Kind, Is.EqualTo(ConfigKind.Routes));
        Assert.That(add.Item.GetRawText(), Is.EqualTo(Edits.Item(new RouteConfig("new", [new RouteTurnout("t1", "normal")])).GetRawText()));
        Assert.That(cut.FindAll(".dcc-route-set"), Is.Empty, "nothing to set while adding");
    }

    [Test]
    public async Task A_rename_sends_a_rename_then_an_update() {
        var cut = await RenderAsync("routes/A-to-B");

        Type(cut, cut.Find(".dcc-form"), "Id", "A-to-B2");
        await SaveAsync(cut);

        var edits = SentEdits();
        Assert.Multiple(() => {
            Assert.That(edits[0], Is.EqualTo(new ConfigEdit.Rename(ConfigKind.Routes, "A-to-B", "A-to-B2")));
            Assert.That(edits[1], Is.InstanceOf<ConfigEdit.Update>());
            Assert.That(edits, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task Set_this_route_sets_the_saved_route() {
        var cut = await RenderAsync("routes/A-to-B");
        Named(cut, "Remove step 1").Click(); // the unsaved form is not what is set

        var set = cut.Find(".dcc-route-set");
        Assert.That(set.QuerySelector("h2")!.TextContent, Is.EqualTo("Set this route"));
        await cut.InvokeAsync(() => set.QuerySelector("button.dcc-chip")!.Click());

        Assert.That(_control.Calls.Where(c => c.Method == "SetRouteAsync").Select(c => c.Args[0]), Is.EqualTo(new[] { "A-to-B" }));
        Assert.That(_control.Calls.Where(c => c.Method == "EditAsync"), Is.Empty);
    }

    [Test]
    public async Task A_route_not_on_the_layout_says_so() {
        var cut = await RenderAsync("routes/nope");

        Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("There is no route nope on this layout."));
            Assert.That(cut.FindAll("input"), Is.Empty);
        });
    }

    [Test]
    public async Task Every_control_has_a_visible_label() {
        var cut = await RenderAsync("routes/A-to-B");

        foreach (var box in cut.FindAll("[role=combobox]")) {
            var by = box.GetAttribute("aria-labelledby");
            Assert.That(by is not null && cut.Find($"[id='{by}']").TextContent.Trim().Length > 0, Is.True, $"{box.OuterHtml} has a label");
        }
        foreach (var input in cut.FindAll("input:not([type=hidden]):not([aria-hidden=true])")) {
            var id = input.GetAttribute("id");
            Assert.That(id is not null && cut.FindAll($"label[for='{id}']").Count > 0, Is.True, $"input {input.OuterHtml} has a label");
        }
    }

    [Test]
    public async Task A_way_traced_on_a_panel_becomes_the_steps() {
        _control.State = _control.State with { Config = _control.State.Config with { Panels = [DCCRailway.Web.Test.Panels.PanelFixtures.RoutePanel()] } };
        var cut = await RenderAsync("add/routes");
        Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Does.Contain("Trace on a panel"));

        cut.Find("[data-piece='0']").Click();
        cut.Find("[data-piece='8']").Click();
        Button(cut, "Use this way").Click();

        Assert.That(Steps(cut), Is.EqualTo(new[] { "1 t1 normal", "2 t2 thrown" }));
    }

    [Test]
    public async Task The_page_says_what_setting_it_would_do_and_its_clashes() {
        var cut = await RenderAsync("routes/A-to-B");

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Does.Contain("Setting it would").And.Contain("Clashes"));
            Assert.That(cut.Find(".dcc-would").TextContent, Does.Contain("move t1 (not known → normal)"));
        });
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private List<NotificationMessage> Notes() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private string ItemText() => SentEdits().Last() switch {
        ConfigEdit.Add a    => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e               => throw new AssertionException(e.ToString())
    };

    private RouteConfig Sent() => JsonSerializer.Deserialize<RouteConfig>(ItemText(), ApiJson.Options)!;

    /// <summary>Each step as "number turnout position", from what the row shows.</summary>
    private static List<string> Steps(IRenderedComponent<RouteItem> cut) =>
        cut.FindAll(".dcc-step").Select(row => {
            var number = row.QuerySelector(".dcc-step-number")!.TextContent.Trim();
            var turnout = DropDownOf(cut, row, "Turnout").Value;
            var position = DropDownOf(cut, row, "Position").Value;
            return $"{number} {turnout} {position}";
        }).ToList();

    private static IElement Field(IRenderedComponent<RouteItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static void Type(IRenderedComponent<RouteItem> cut, IElement scope, string label, string value) {
        var input = Field(cut, scope, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    private static RadzenDropDown<string> DropDownOf(IRenderedComponent<RouteItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {scope.OuterHtml}");
        return cut.FindComponents<RadzenDropDown<string>>()
                  .Single(d => d.Find("[role=combobox]").GetAttribute("aria-labelledby") == l.GetAttribute("id")).Instance;
    }

    private static Task ChooseAsync(IRenderedComponent<RouteItem> cut, IElement scope, string label, string value) {
        var dropDown = DropDownOf(cut, scope, label);
        return cut.InvokeAsync(() => dropDown.ValueChanged.InvokeAsync(value));
    }

    private static List<string> Options(IRenderedComponent<RouteItem> cut, IElement scope, string label) {
        var l = scope.QuerySelectorAll("label").First(e => e.TextContent.Trim() == label);
        var box = cut.FindAll("[role=combobox]").Single(b => b.GetAttribute("aria-labelledby") == l.GetAttribute("id"));
        return cut.FindAll($"[id='{box.GetAttribute("aria-controls")}'] li").Select(li => li.TextContent.Trim()).ToList();
    }

    private static IElement Button(IRenderedComponent<RouteItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static IElement Named(IRenderedComponent<RouteItem> cut, string name) =>
        cut.FindAll("button").FirstOrDefault(b => b.GetAttribute("aria-label") == name) ?? throw new AssertionException($"no button named '{name}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<RouteItem> cut) {
        var save = Button(cut, "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
    }

    private async Task<IRenderedComponent<RouteItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[1]);
        return _ctx.Render<RouteItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private static RouteConfig AToB() =>
        new("A-to-B", [new RouteTurnout("t1", "normal"), new RouteTurnout("t2", "thrown"), new RouteTurnout("t3", "normal")]) {
            Name = "A to B", Area = "Main line", Group = "Chelsea Yard ladder", From = "A", To = "B", StepMs = 400, Note = "the main route"
        };

    private static RailwaySnapshot Layout() {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        TurnoutConfig[] turnouts = [new("t1", "sim", 1) { Name = "Main crossover" }, new("t2", "sim", 2), new("t3", "sim", 3), new("t4", "sim", 4)];
        RouteConfig[] routes = [AToB()];
        var snapshot = FakeControl.SnapshotOf(connections: connections, turnouts: turnouts);
        return snapshot with {
            Config = snapshot.Config with { Routes = routes },
            Routes = [new RouteSnapshot("A-to-B", "A to B", RouteState.Inactive)]
        };
    }
}
