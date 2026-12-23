using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.PageParts;

namespace DCCRailway.Web.Test;

/// <summary>The Rolling stock tab: the tabs beside the roster, the list of cars, and a car's page with its picture.</summary>
[TestFixture]
public class StockPagesTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    internal static readonly StockConfig Boxcar = new("bx1") { Name = "Boxcar", Type = "boxcar", Road = "CN", RoadNumber = "40123", Length = 120, Tags = ["40ft"] };
    internal static readonly StockConfig Hopper = new("hp1") { Name = "Hopper", Type = "hopper", Road = "CP", RoadNumber = "112" };

    internal static RailwaySnapshot Layout() {
        var s = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
            locos: [new LocoConfig("gp9", 3204, "sim") { Name = "GP9" }, new LocoConfig("sw1", 42, "sim") { Name = "Switcher" }], defaultThrottleConnection: "sim");
        return s with { Config = s.Config with { Stock = [Boxcar, Hopper, new StockConfig("cab1") { Type = "caboose" }], Trains = [new TrainConfig("local", ["gp9"], ["bx1"]) { Name = "Local" }] } };
    }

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

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private async Task<IRenderedComponent<T>> RenderAsync<T>(string address, Action<ComponentParameterCollectionBuilder<T>>? more = null) where T : IComponent {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        return _ctx.Render<T>(p => {
            more?.Invoke(p);
            p.AddCascadingValue(_session!.State!);
        });
    }

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    [Test]
    public async Task Tabs_link_the_three_lists() {
        var cut = await RenderAsync<StockList>("stock");

        var links = cut.FindAll("nav.dcc-list-tabs a");
        Assert.Multiple(() => {
            Assert.That(links.Select(a => (a.TextContent.Trim().Split(',')[0], a.GetAttribute("href"))), Is.EqualTo(new[] {
                ("Locos", "roster"), ("Rolling stock", "stock"), ("Consists", "trains")
            }));
            Assert.That(links.Single(a => a.GetAttribute("aria-current") == "page").TextContent.Trim(), Does.StartWith("Rolling stock, "));
        });
        var roster = await RenderAsync<DCCRailway.Web.Pages.Roster>("roster");
        Assert.That(roster.Find("nav.dcc-list-tabs a[aria-current=page]").TextContent.Trim(), Does.StartWith("Locos, "));
    }

    [Test]
    public async Task The_list_shows_each_car_and_filters_by_type() {
        var cut = await RenderAsync<StockList>("stock");

        var rows = cut.FindAll(".dcc-stock-row");
        Assert.Multiple(() => {
            Assert.That(rows, Has.Count.EqualTo(3));
            var boxcar = rows.Single(r => r.TextContent.Contains("bx1"));
            Assert.That(boxcar.QuerySelectorAll("td").Skip(1).Select(td => td.TextContent.Trim()), Is.EqualTo(new[] { "boxcar", "CN 40123", "120 mm", "local" }));
            Assert.That(boxcar.TextContent, Does.Contain("Boxcar").And.Contain("CN 40123").And.Contain("120 mm").And.Contain("40ft"));
            Assert.That(boxcar.QuerySelector(".dcc-stock-train")!.GetAttribute("title"), Is.EqualTo("in train local"));
            Assert.That(cut.FindAll("table.dcc-list[data-kind=stock] thead th").Select(t => t.TextContent.Trim()),
                Is.EqualTo(new[] { "Name", "Type", "Road and number", "Length", "Train" }));
            Assert.That(rows.Select(r => r.QuerySelector("a")!.GetAttribute("href")), Does.Contain("stock/bx1"));
        });

        cut.FindAll(".dcc-list-filter > a").Single(a => a.TextContent.Trim().StartsWith("hopper", StringComparison.OrdinalIgnoreCase)).Click();

        Assert.That(cut.FindAll(".dcc-stock-row").Select(r => r.QuerySelector(".dcc-grid-item-id")!.TextContent), Is.EqualTo(new[] { "hp1" }));
    }

    [Test]
    public async Task Cars_with_one_road_are_listed_by_their_numbers_in_order() {
        var s = Layout();
        _control = new FakeControl(s with { Config = s.Config with {
            Stock = [new StockConfig("a") { Type = "boxcar", Road = "CN", RoadNumber = "1000" }, new StockConfig("b") { Type = "boxcar", Road = "CN", RoadNumber = "999" }],
            Trains = [] } });
        var cut = await RenderAsync<StockList>("stock");

        Assert.That(cut.FindAll(".dcc-stock-row .dcc-grid-item-id").Select(e => e.TextContent), Is.EqualTo(new[] { "b", "a" }));
    }

    [Test] // R4b final review: a type filter's address shows that type when opened or reloaded
    public async Task A_type_in_the_address_shows_only_that_type() {
        var cut = await RenderAsync<StockList>("stock?type=hopper");

        Assert.That(cut.FindAll(".dcc-stock-row .dcc-grid-item-id").Select(e => e.TextContent), Is.EqualTo(new[] { "hp1" }));
        Assert.That(cut.Find(".dcc-list-filter > a[aria-current=true]").TextContent.Trim(), Does.StartWith("hopper"));
    }

    [Test]
    public async Task No_stock_says_so() {
        var s = Layout();
        _control = new FakeControl(s with { Config = s.Config with { Stock = [], Trains = [] } });

        var cut = await RenderAsync<StockList>("stock");

        Assert.That(cut.Find(".dcc-section-empty").TextContent.Trim(), Is.EqualTo("No rolling stock yet. Add a car to start."));
    }

    [Test]
    public async Task Adding_a_car_sends_it() {
        var cut = await RenderAsync<StockItem>("add/stock");
        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a car"));

        Type(cut, "Id", "bx9");
        Type(cut, "Name", "Boxcar");
        Type(cut, "Type", "boxcar");
        Type(cut, "Road", "CN");
        Type(cut, "Number", "40999");
        Type(cut, "Length (mm)", "125");
        await cut.InvokeAsync(() => Button(cut, "Save").Click());

        var add = (ConfigEdit.Add)SentEdits().Single();
        var car = JsonSerializer.Deserialize<StockConfig>(add.Item.GetRawText(), ApiJson.Options)!;
        Assert.Multiple(() => {
            Assert.That(add.Kind, Is.EqualTo(ConfigKind.Stock));
            Assert.That((car.Id, car.Name, car.Type, car.Road, car.RoadNumber, car.Length), Is.EqualTo(("bx9", "Boxcar", "boxcar", "CN", "40999", (double?)125)));
        });
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo("http://localhost/stock")), Wait);
    }

    [Test]
    public async Task A_length_of_zero_says_it_must_be_more_than_zero() {
        var cut = await RenderAsync<StockItem>("add/stock");

        Type(cut, "Length (mm)", "0");

        var length = Field(cut, "Length (mm)");
        Assert.Multiple(() => {
            Assert.That(length.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.Find("#" + length.GetAttribute("aria-describedby")).TextContent, Is.EqualTo("The length must be more than 0 mm, or blank for none."));
        });
        Type(cut, "Length (mm)", "40");
        Assert.That(cut.FindAll(".dcc-field-error"), Is.Empty);
    }

    [Test]
    public async Task The_type_suggests_the_usual_and_the_layouts_types() {
        var cut = await RenderAsync<StockItem>("stock/bx1", p => p.Add(c => c.Id, "bx1"));

        var list = Field(cut, "Type").GetAttribute("list");
        Assert.That(cut.FindAll($"datalist[id='{list}'] option").Select(o => o.GetAttribute("value")),
            Is.SupersetOf(new[] { "boxcar", "hopper", "caboose", "tank car", "flat car", "gondola", "coach" }));
    }

    [Test]
    public async Task A_saved_car_uploads_a_picture_at_once() {
        var cut = await RenderAsync<StockItem>("stock/bx1", p => p.Add(c => c.Id, "bx1"));

        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "bx1.png", contentType: "image/png"));

        cut.WaitForAssertion(() => Assert.That(_control.Calls.Any(c => c.Method == "SetStockImageAsync"), Is.True), Wait);
        Assert.That(_control.Calls.Last(c => c.Method == "SetStockImageAsync").Args[0], Is.EqualTo("bx1"));
    }

    [Test]
    public async Task A_new_car_has_no_picture_until_saved() {
        var cut = await RenderAsync<StockItem>("add/stock");

        Assert.That(cut.Find(".dcc-loco-picture-field").TextContent, Does.Contain("Save the car first to add a picture."));
    }

    [Test]
    public void A_loco_or_car_in_a_train_is_used_by_it() {
        var c = Layout().Config;

        Assert.Multiple(() => {
            Assert.That(Edits.UsesOf(c, ConfigKind.Locos, "gp9"), Is.EqualTo(new[] { "train local" }));
            Assert.That(Edits.UsesOf(c, ConfigKind.Stock, "bx1"), Is.EqualTo(new[] { "train local" }));
            Assert.That(Edits.UsesOf(c, ConfigKind.Stock, "hp1"), Is.Empty);
        });
    }
}
