using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>Accessories › Turntables: the tab's list, and a turntable's edit page with its bays.</summary>
[TestFixture]
public class TurntablePageTests {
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

    private static readonly TurntableConfig Tt = new("tt") {
        Name = "Shed turntable", Connection = "sim", Area = "Yard", Steps = 8,
        Bays = [
            new TurntableBay(1) { Name = "Lead", Join = "A", Address = 201, State = DCCTurnoutState.Closed },
            new TurntableBay(2) { Address = 201, State = DCCTurnoutState.Thrown }
        ]
    };

    private static RailwaySnapshot Demo(int? at = null) {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        var snapshot = FakeControl.SnapshotOf(connections: connections, turnouts: [new TurnoutConfig("t1", "sim", 1)]);
        return snapshot with {
            Config = snapshot.Config with {
                Turntables = [Tt], Blocks = [new BlockConfig("A", []) { Name = "Block A" }, new BlockConfig("E", []) { Name = "Block E" }], Routes = [new RouteConfig("to-shed", [new RouteTurnout("t1", "thrown")])] },
            Turntables = [new TurntableSnapshot("tt", at)]
        };
    }

    // ---- the tab

    [Test]
    public async Task The_tab_lists_turntables() {
        var cut = await ListAsync();

        var row = cut.FindAll("tbody tr").Single(r => r.GetAttribute("data-id") == "tt");
        var cells = row.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToList();
        Assert.That(cells[0], Is.EqualTo("tt Shed turntable"));
        Assert.That(cells[2], Is.EqualTo("sim"), "Wired to: its connection");
        Assert.That(cells[3], Is.EqualTo("2"), "Bays");
        Assert.That(cells[5], Is.EqualTo("Not known"), "Now: not known yet, in the style's word");
        Assert.That(row.QuerySelectorAll("td")[5].QuerySelector(".dcc-lampdot")!.ClassList, Does.Contain("dcc-lampdot--unknown"), "a grey lamp, never green");
        Assert.That(cut.FindAll(".dcc-list-tabs a").Select(e => e.TextContent.Trim()), Does.Contain("Turntables, 1"));
    }

    [Test]
    public async Task The_tab_says_the_bay_it_is_at() {
        _control.State = Demo(at: 2);
        var cut = await ListAsync();

        var row = cut.FindAll("tbody tr").Single(r => r.GetAttribute("data-id") == "tt");
        Assert.That(row.QuerySelectorAll("td")[5].TextContent.Trim(), Is.EqualTo("At step 2"));
        Assert.That(row.QuerySelectorAll("td")[5].QuerySelector(".dcc-lampdot")!.ClassList, Does.Contain("dcc-lampdot--on"));
    }

    // ---- the edit page

    [Test]
    public async Task A_bay_sends_an_accessory_or_a_route() {
        var cut = await EditAsync();

        Bay(cut, 2).QuerySelector("select[data-field=sends]")!.Change("route");

        cut.WaitForAssertion(() => {
            var bay = Bay(cut, 2);
            Assert.That(bay.QuerySelector("select[data-field=route]"), Is.Not.Null, "the route drop-down");
            Assert.That(bay.QuerySelector("input[data-field=address]"), Is.Null, "no address");
        }, Wait);
        await SaveAsync(cut);
        var sent = Sent();
        Assert.That((sent.Bays[1].Address, sent.Bays[1].Route), Is.EqualTo(((int?)null, "to-shed")), "the address cleared; the first route chosen");
    }

    [Test]
    public async Task The_steps_and_ranges_fields_follow_the_bays() {
        var cut = await EditAsync();

        Assert.That(cut.Find("input.dcc-tt-steps").GetAttribute("value"), Is.EqualTo("8"));
        Assert.That(cut.Find(".dcc-tt-every").TextContent.Trim(), Is.EqualTo("one step every 45°"));
        Assert.That(cut.Find("input.dcc-tt-ranges").GetAttribute("value"), Is.EqualTo("1, 2"));

        cut.Find("input.dcc-tt-steps").Change("18");
        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-tt-every").TextContent.Trim(), Is.EqualTo("one step every 20°")), Wait);
        await SaveAsync(cut);
        Assert.That(Sent().Steps, Is.EqualTo(18));
    }

    [Test]
    public async Task Typing_ranges_adds_and_removes_bays() {
        var cut = await EditAsync();

        cut.Find("input.dcc-tt-ranges").Change("1–4, 6");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-bay"), Has.Count.EqualTo(5)), Wait);
        await SaveAsync(cut);

        var sent = Sent().Bays;
        Assert.That(sent.Select(b => (b.Number, b.Address, b.State)), Is.EqualTo(new[] {
            (1, (int?)201, DCCTurnoutState.Closed), (2, 201, DCCTurnoutState.Thrown), (3, 202, DCCTurnoutState.Closed),
            (4, 203, DCCTurnoutState.Closed), (6, 204, DCCTurnoutState.Closed)
        }), "kept as they were; new steps take the next address, closed");
        Assert.That(sent[0].Name, Is.EqualTo("Lead"));
    }

    [Test]
    public async Task Removing_a_step_from_the_ranges_drops_its_bay() {
        var cut = await EditAsync();

        cut.Find("input.dcc-tt-ranges").Change("2");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-bay"), Has.Count.EqualTo(1)), Wait);
        await SaveAsync(cut);

        Assert.That(Sent().Bays.Select(b => b.Number), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public async Task Bad_ranges_say_what_is_wrong_and_change_nothing() {
        var cut = await EditAsync();

        cut.Find("input.dcc-tt-ranges").Change("1-4, 12");

        cut.WaitForAssertion(() => Assert.That(cut.Find(".dcc-tt-problems").TextContent, Does.Contain("'12' is beyond 8 steps")), Wait);
        Assert.That(cut.FindAll(".dcc-bay"), Has.Count.EqualTo(2));
        Assert.That(cut.Find("input.dcc-tt-ranges").GetAttribute("value"), Is.EqualTo("1-4, 12"), "what was typed stays to be fixed");
    }

    [Test] // R8 final review I3: a bad entry outlived changes made elsewhere on the page
    public async Task A_bad_entry_gives_way_to_a_click_on_the_circle() {
        var cut = await EditAsync();
        cut.Find("input.dcc-tt-ranges").Change("1-4, 12");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-tt-problems"), Has.Count.EqualTo(1)), Wait);

        await cut.InvokeAsync(() => cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay").Single(b => b.GetAttribute("data-step") == "5").Click());

        cut.WaitForAssertion(() => {
            Assert.That(cut.FindAll(".dcc-tt-problems"), Is.Empty);
            Assert.That(cut.Find("input.dcc-tt-ranges").GetAttribute("value"), Is.EqualTo("1, 2, 5"));
        }, Wait);
    }

    [Test] // R8 final review I3: Save went ahead and dropped the typed steps
    public async Task Save_waits_while_the_steps_with_a_track_cannot_be_applied() {
        var cut = await EditAsync();
        Bay(cut, 1).QuerySelector("input[data-field=name]")!.Input("Main lead");

        cut.Find("input.dcc-tt-ranges").Change("1-4, 12");

        cut.WaitForAssertion(() => Assert.That(Button(cut, "Save").HasAttribute("disabled"), Is.True), Wait);
        cut.Find("input.dcc-tt-ranges").Change("1-4");
        cut.WaitForAssertion(() => Assert.That(Button(cut, "Save").HasAttribute("disabled"), Is.False), Wait);
    }

    [Test] // R8 final review M3: an odd count with both ends showed far ends and no problem
    public async Task An_odd_count_with_both_ends_is_in_the_check_and_shows_no_far_end() {
        var cut = await EditAsync();

        cut.Find("input.dcc-tt-steps").Change("9");

        cut.WaitForAssertion(() => {
            Assert.That(cut.FindAll(".dcc-tt-far").Select(e => e.TextContent.Trim()), Is.All.EqualTo("—"));
            Assert.That(cut.FindAll(".dcc-tt-check li").Select(e => e.TextContent.Trim()),
                Does.Contain("Both ends cannot line up with 9 steps: use an even number, or one end only."));
        }, Wait);
    }

    [Test]
    public async Task The_table_shows_each_steps_angle_far_end_and_join() {
        var cut = await EditAsync();

        var two = Bay(cut, 2);
        Assert.That(two.QuerySelector(".dcc-tt-angle")!.TextContent.Trim(), Is.EqualTo("45°"));
        Assert.That(two.QuerySelector(".dcc-tt-far")!.TextContent.Trim(), Is.EqualTo("6 (no track)"));
        Assert.That(Bay(cut, 1).QuerySelector(".dcc-tt-far")!.TextContent.Trim(), Is.EqualTo("5 (no track)"));
        var join = two.QuerySelector("select[data-field=join]")!;
        Assert.That(join.QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "Not joined", "Block A", "Block E" }));

        join.Change("E");
        await SaveAsync(cut);
        Assert.That(Sent().Bays[1].Join, Is.EqualTo("E"));
    }

    [Test]
    public async Task One_end_only_hides_the_far_end() {
        var cut = await EditAsync();
        Assert.That(Ends(cut).Select(l => (l.TextContent.Trim(), l.QuerySelector("input")!.HasAttribute("checked"))),
            Is.EqualTo(new[] { ("Both ends line up", true), ("One end only", false) }));

        await cut.InvokeAsync(() => Ends(cut)[1].QuerySelector("input")!.Change(true));

        cut.WaitForAssertion(() => {
            Assert.That(Ends(cut)[1].QuerySelector("input")!.HasAttribute("checked"), Is.True);
            Assert.That(cut.FindAll(".dcc-tt-far").Select(e => e.TextContent.Trim()), Is.EqualTo(new[] { "—", "—" }));
        }, Wait);
        await SaveAsync(cut);
        Assert.That(Sent().BothEnds, Is.False);
    }

    [Test]
    public async Task The_check_lists_unjoined_steps() {
        var cut = await EditAsync();

        var check = cut.Find(".dcc-tt-check");
        Assert.That(check.QuerySelector("h3")!.TextContent.Trim(), Is.EqualTo("Check · 1 thing to fix"));
        Assert.That(check.QuerySelectorAll("li").Select(e => e.TextContent.Trim()), Is.EqualTo(new[] { "Step 2 has a track but nothing is joined to it." }));

        Bay(cut, 2).QuerySelector("select[data-field=join]")!.Change("E");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-tt-check"), Is.Empty), Wait);
    }

    [Test]
    public async Task Turn_to_it_turns_the_saved_turntable() {
        var cut = await EditAsync();

        await cut.InvokeAsync(() => Bay(cut, 2).QuerySelector("button.dcc-tt-turn")!.Click());

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Where(c => c.Method == "TurnTurntableAsync").Select(c => (c.Args[0], c.Args[1])),
            Is.EqualTo(new[] { ((object?)"tt", (object?)2) })), Wait);
    }

    [Test]
    public async Task A_step_not_yet_saved_cannot_be_turned_to() {
        var cut = await EditAsync();

        cut.Find("input.dcc-tt-ranges").Change("1, 2, 3");

        cut.WaitForAssertion(() => Assert.That(Bay(cut, 3).QuerySelector("button.dcc-tt-turn")!.HasAttribute("disabled"), Is.True), Wait);
        Assert.That(Bay(cut, 2).QuerySelector("button.dcc-tt-turn")!.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task Saving_posts_the_turntable() {
        var cut = await EditAsync();

        Bay(cut, 1).QuerySelector("input[data-field=name]")!.Input("Main lead");
        await SaveAsync(cut);

        var expected = Tt with { Bays = [Tt.Bays[0] with { Name = "Main lead" }, Tt.Bays[1]] };
        Assert.That(Edits.Item(Sent()).GetRawText(), Is.EqualTo(Edits.Item(expected).GetRawText()));
    }

    [Test]
    public async Task The_checkers_messages_show_on_the_page() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("turntable 'tt': bay 2 joins unknown block 'x'", "turntables", "tt")]);
        var cut = await EditAsync();

        Bay(cut, 1).QuerySelector("input[data-field=name]")!.Input("Lead 1");
        await SaveAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-checker-mine li").Select(e => e.TextContent),
            Is.EqualTo(new[] { "turntable 'tt': bay 2 joins unknown block 'x'" })), Wait);
    }

    [Test]
    public async Task A_new_turntable_starts_with_no_bays_on_the_first_connection() {
        var cut = await RenderItemAsync("add/turntables", "turntables", null);

        Assert.That(cut.FindAll(".dcc-bay"), Is.Empty);
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a turntable"));
    }

    [Test]
    public async Task The_edit_page_shows_the_wheel_as_the_form_has_it() {
        var cut = await EditAsync();
        Assert.That(cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay"), Has.Count.EqualTo(8), "every step, to click");
        Assert.That(cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay--none"), Has.Count.EqualTo(6));

        await cut.InvokeAsync(() => cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay").Single(b => b.GetAttribute("data-step") == "5").Click());

        cut.WaitForAssertion(() => {
            Assert.That(cut.FindAll(".dcc-bay"), Has.Count.EqualTo(3));
            Assert.That(cut.Find("input.dcc-tt-ranges").GetAttribute("value"), Is.EqualTo("1, 2, 5"));
            Assert.That(cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay--none"), Has.Count.EqualTo(5));
        }, Wait);
        Assert.That(_control.Calls.Any(c => c.Method == "TurnTurntableAsync"), Is.False, "a preview sends nothing");
    }

    [Test]
    public async Task The_preview_says_where_the_far_end_is() {
        _control.State = Demo(at: 2);
        var cut = await EditAsync();

        Assert.That(cut.Find(".dcc-tt-where").TextContent.Trim(), Is.EqualTo("The bridge is at step 2, so its far end is at 6. Grey steps have no track."));
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private TurntableConfig Sent() {
        var edits = (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;
        var item = edits.OfType<ConfigEdit.Update>().Single().Item;
        return System.Text.Json.JsonSerializer.Deserialize<TurntableConfig>(item.GetRawText(), ApiJson.Options)!;
    }

    private static IElement Bay(IRenderedComponent<AccessoryItem> cut, int number) =>
        cut.FindAll(".dcc-bay").Single(b => b.GetAttribute("data-bay") == number.ToString());

    private static IReadOnlyList<IElement> Ends(IRenderedComponent<AccessoryItem> cut) =>
        cut.Find(".dcc-tt-ends [role=radiogroup]").QuerySelectorAll("label").ToList();

    private static IElement Button(IRenderedComponent<AccessoryItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<AccessoryItem> cut) {
        var save = Button(cut, "Save");
        Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        await cut.InvokeAsync(() => save.Click());
        cut.WaitForAssertion(() => { }, Wait);
    }

    private Task<IRenderedComponent<AccessoryItem>> EditAsync() => RenderItemAsync("accessories/turntables/tt", "turntables", "tt");

    private async Task<IRenderedComponent<AccessoryItem>> RenderItemAsync(string address, string kind, string? id) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<AccessoryItem>(p => {
            p.Add(c => c.Kind, kind);
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private async Task<IRenderedComponent<Accessories>> ListAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo("accessories/turntables");
        return _ctx.Render<Accessories>(p => {
            p.Add(c => c.Kind, "turntables");
            p.AddCascadingValue(_session!.State!);
        });
    }
}
