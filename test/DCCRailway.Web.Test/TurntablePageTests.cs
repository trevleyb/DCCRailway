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
        Name = "Shed turntable", Connection = "sim", Area = "Yard",
        Bays = [
            new TurntableBay(1) { Name = "Lead", Angle = 0, Address = 201, State = DCCTurnoutState.Closed },
            new TurntableBay(2) { Angle = 30, Address = 201, State = DCCTurnoutState.Thrown }
        ]
    };

    private static RailwaySnapshot Demo(int? at = null) {
        var connections = new[] { new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        var snapshot = FakeControl.SnapshotOf(connections: connections, turnouts: [new TurnoutConfig("t1", "sim", 1)]);
        return snapshot with {
            Config = snapshot.Config with { Turntables = [Tt], Routes = [new RouteConfig("to-shed", [new RouteTurnout("t1", "thrown")])] },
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
        Assert.That(row.QuerySelectorAll("td")[5].TextContent.Trim(), Is.EqualTo("At bay 2"));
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
    public async Task Add_bay_takes_the_next_number_and_a_free_angle() {
        var cut = await EditAsync();

        await cut.InvokeAsync(() => Button(cut, "Add a bay").Click());
        await SaveAsync(cut);

        var added = Sent().Bays[2];
        Assert.That((added.Number, added.Angle, added.Address, added.State), Is.EqualTo((3, 60, (int?)201, DCCTurnoutState.Closed)));
    }

    [Test]
    public async Task Removing_a_bay_drops_it() {
        var cut = await EditAsync();

        await cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.GetAttribute("aria-label") == "Remove bay 1").Click());
        await SaveAsync(cut);

        Assert.That(Sent().Bays.Select(b => b.Number), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public async Task Saving_posts_the_turntable() {
        var cut = await EditAsync();

        var angle = Bay(cut, 2).QuerySelector("input[data-field=angle]")!;
        angle.Change("90");
        Bay(cut, 1).QuerySelector("input[data-field=name]")!.Input("Main lead");
        await SaveAsync(cut);

        var expected = Tt with {
            Bays = [Tt.Bays[0] with { Name = "Main lead" }, Tt.Bays[1] with { Angle = 90 }]
        };
        Assert.That(Edits.Item(Sent()).GetRawText(), Is.EqualTo(Edits.Item(expected).GetRawText()));
    }

    [Test]
    public async Task The_checkers_messages_show_on_the_page() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("turntable 'tt': bays 2 and 5 share angle 90", "turntables", "tt")]);
        var cut = await EditAsync();

        Bay(cut, 1).QuerySelector("input[data-field=name]")!.Input("Lead 1");
        await SaveAsync(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-checker-mine li").Select(e => e.TextContent),
            Is.EqualTo(new[] { "turntable 'tt': bays 2 and 5 share angle 90" })), Wait);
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
        Assert.That(cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay"), Has.Count.EqualTo(2));

        await cut.InvokeAsync(() => Button(cut, "Add a bay").Click());

        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay"), Has.Count.EqualTo(3)), Wait);
        Assert.That(cut.FindAll(".dcc-wheel-preview .dcc-wheel-bay").All(b => b.HasAttribute("disabled")), Is.True, "a preview sends nothing");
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
