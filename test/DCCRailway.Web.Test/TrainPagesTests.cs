using System.Text.Json;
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
using static DCCRailway.Web.Test.PageParts;

namespace DCCRailway.Web.Test;

/// <summary>The Trains tab and a train's page: built by dragging locos and cars, or with buttons.</summary>
[TestFixture]
public class TrainPagesTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(StockPagesTests.Layout());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private async Task<IRenderedComponent<T>> RenderAsync<T>(string address, Action<ComponentParameterCollectionBuilder<T>>? more = null) where T : IComponent {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<T>(p => {
            more?.Invoke(p);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private TrainConfig Sent() {
        var edit = ((IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!).Single();
        return JsonSerializer.Deserialize<TrainConfig>(edit switch { ConfigEdit.Add a => a.Item.GetRawText(), ConfigEdit.Update u => u.Item.GetRawText(), _ => "" }, ApiJson.Options)!;
    }

    private static IReadOnlyList<string> Ids(IRenderedComponent<TrainItem> cut, string list) =>
        cut.FindAll($"{list} > li").Select(li => li.GetAttribute("data-id")!).ToList();

    [Test]
    public async Task Trains_are_listed_with_their_numbers_in_order() {
        var s = StockPagesTests.Layout();
        _control = new FakeControl(s with { Config = s.Config with { Trains = [new TrainConfig("t10", ["gp9"], []), new TrainConfig("t9", ["sw1"], []), new TrainConfig("T2", [], ["bx1"])] } });
        var cut = await RenderAsync<Trains>("trains");

        Assert.That(cut.FindAll(".dcc-train-row a").Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "trains/T2", "trains/t9", "trains/t10" }));
    }

    [Test]
    public async Task The_list_shows_each_train() {
        var cut = await RenderAsync<Trains>("trains");

        var row = cut.Find(".dcc-train-row");
        Assert.Multiple(() => {
            Assert.That(row.QuerySelectorAll("td").Skip(1).Select(td => td.TextContent.Trim()), Is.EqualTo(new[] { "gp9", "1 car", "120 mm" }));
            Assert.That(row.TextContent, Does.Contain("local").And.Contain("Local"));
            Assert.That(cut.FindAll("table.dcc-list[data-kind=trains] thead th").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Name", "Locos", "Cars", "Length" }));
            Assert.That(row.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("trains/local"));
            Assert.That(cut.Find("nav.dcc-list-tabs a[aria-current=page]").TextContent.Trim(), Does.StartWith("Consists, "));
        });
    }

    [Test]
    public async Task No_trains_says_so() {
        var s = StockPagesTests.Layout();
        _control = new FakeControl(s with { Config = s.Config with { Trains = [] } });

        var cut = await RenderAsync<Trains>("trains");

        Assert.That(cut.Find(".dcc-section-empty").TextContent.Trim(), Is.EqualTo("No trains yet. Add a train to build one."));
    }

    [Test]
    public async Task Building_with_buttons_and_saving_sends_the_train() {
        var cut = await RenderAsync<TrainItem>("add/trains");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a train"));
        Type(cut, "Id", "yard-job");
        Type(cut, "Name", "Yard job");

        Named(cut, "Add sw1").Click();
        Named(cut, "Add hp1").Click();
        Named(cut, "Add cab1").Click();
        Named(cut, "Move cab1 up").Click();
        await cut.InvokeAsync(() => Button(cut, "Save").Click());

        var t = Sent();
        Assert.That((t.Id, t.Name, t.Locos, t.Stock), Is.EqualTo(("yard-job", "Yard job", new[] { "sw1" }, new[] { "cab1", "hp1" })));
    }

    [Test]
    public async Task Only_locos_and_cars_in_no_other_train_are_offered() {
        var cut = await RenderAsync<TrainItem>("add/trains");

        Assert.That(cut.FindAll("ul.dcc-train-available > li").Select(li => li.GetAttribute("data-id")), Is.EqualTo(new[] { "sw1", "hp1", "cab1" }));
    }

    [Test]
    public async Task Dropping_an_available_car_on_the_cars_adds_it_and_on_the_locos_does_not() {
        var cut = await RenderAsync<TrainItem>("trains/local", p => p.Add(c => c.Id, "local"));

        cut.Find("ul.dcc-train-available > li[data-id='hp1']").DragStart();
        cut.Find("ol.dcc-train-locos").Drop();
        Assert.That(Ids(cut, "ol.dcc-train-cars"), Is.EqualTo(new[] { "bx1" }));

        cut.Find("ul.dcc-train-available > li[data-id='hp1']").DragStart();
        cut.Find("ol.dcc-train-cars").Drop();
        Assert.That(Ids(cut, "ol.dcc-train-cars"), Is.EqualTo(new[] { "bx1", "hp1" }));

        cut.Find("ul.dcc-train-available > li[data-id='cab1']").DragStart();
        cut.Find("ol.dcc-train-cars > li[data-id='bx1']").Drop();
        Assert.That(Ids(cut, "ol.dcc-train-cars"), Is.EqualTo(new[] { "cab1", "bx1", "hp1" }));
    }

    [Test]
    public async Task A_cancelled_drag_leaves_nothing_for_a_later_drop() {
        var cut = await RenderAsync<TrainItem>("trains/local", p => p.Add(c => c.Id, "local"));

        var hopper = cut.Find("ul.dcc-train-available > li[data-id='hp1']");
        hopper.DragStart();
        hopper.DragEnd();
        cut.Find("ol.dcc-train-cars").Drop();

        Assert.That(Ids(cut, "ol.dcc-train-cars"), Is.EqualTo(new[] { "bx1" }));
    }

    [Test]
    public async Task Dropping_a_car_on_another_moves_it_before_that_one() {
        var cut = await RenderAsync<TrainItem>("trains/local", p => p.Add(c => c.Id, "local"));
        Named(cut, "Add hp1").Click();
        Named(cut, "Add cab1").Click();

        cut.Find("ol.dcc-train-cars > li[data-id='cab1']").DragStart();
        cut.Find("ol.dcc-train-cars > li[data-id='bx1']").Drop();

        Assert.That(Ids(cut, "ol.dcc-train-cars"), Is.EqualTo(new[] { "cab1", "bx1", "hp1" }));
    }

    [Test] // deferred minor of the 7B review: a move said nothing to a screen reader
    public async Task Each_move_is_said_where_the_item_now_is() {
        var cut = await RenderAsync<TrainItem>("trains/local", p => p.Add(c => c.Id, "local"));
        string Said() => cut.Find(".dcc-train-builder [role='status']").TextContent;

        Named(cut, "Add hp1").Click();
        Assert.That(Said(), Is.EqualTo("hp1 added: car 2 of 2"));
        Named(cut, "Move hp1 up").Click();
        Assert.That(Said(), Is.EqualTo("hp1 moved: car 1 of 2"));
        Named(cut, "Remove bx1").Click();
        Assert.That(Said(), Is.EqualTo("bx1 removed: 1 car left"));
        cut.Find("ul.dcc-train-available > li[data-id='sw1']").DragStart();
        cut.Find("ol.dcc-train-locos > li[data-id='gp9']").Drop();
        Assert.That(Said(), Is.EqualTo("sw1 added: loco 1 of 2"));
    }

    [Test]
    public async Task A_car_no_longer_in_the_layout_says_so_and_can_be_removed() {
        var s = StockPagesTests.Layout();
        _control = new FakeControl(s with { Config = s.Config with { Trains = [new TrainConfig("local", ["gp9"], ["bx1", "gone"])] } });
        var cut = await RenderAsync<TrainItem>("trains/local", p => p.Add(c => c.Id, "local"));

        Assert.That(cut.Find("ol.dcc-train-cars > li[data-id='gone']").TextContent, Does.Contain("gone (not in the layout)"));
        Named(cut, "Remove gone").Click();
        Assert.That(Ids(cut, "ol.dcc-train-cars"), Is.EqualTo(new[] { "bx1" }));
    }
}
