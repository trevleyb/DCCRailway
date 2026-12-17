using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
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

/// <summary>Add a numbered range of turnouts, lights or sensors in one go.</summary>
[TestFixture]
public class AddRangeTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var connections = new[] { new ConnectionConfig { Id = "nce", Plugin = "Simulator" }, new ConnectionConfig { Id = "sim", Plugin = "Simulator" } };
        var snapshot = FakeControl.SnapshotOf(connections: connections, turnouts: [new TurnoutConfig("x", "sim", 12) { Area = "Yard" }]);
        _control = new FakeControl(snapshot);
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task The_page_starts_from_the_defaults_and_previews_eight() {
        var cut = await RenderAsync("turnouts");

        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a range of turnouts"));
            Assert.That(Field(cut, "Id pattern").GetAttribute("value"), Is.EqualTo("t#"));
            Assert.That(cut.Markup, Does.Contain("# is replaced by the number"));
            Assert.That(Rows(cut), Has.Count.EqualTo(8));
            Assert.That(Rows(cut)[0], Is.EqualTo(new[] { "t1", "1", "" }));
            Assert.That(Button(cut, "Add 8 turnouts").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public async Task The_preview_follows_the_fields() {
        var cut = await RenderAsync("turnouts");

        Type(cut, "First number", "1");
        Type(cut, "How many", "3");
        Type(cut, "First address", "10");
        Type(cut, "Name pattern", "Turnout #");

        Assert.That(Rows(cut), Is.EqualTo(new[] {
            new[] { "t1", "10", "Turnout 1" }, new[] { "t2", "11", "Turnout 2" }, new[] { "t3", "12", "Turnout 3" }
        }));
        Assert.That(cut.FindAll("th").Select(t => t.TextContent), Is.EqualTo(new[] { "Id", "Address", "Name" }));
    }

    [TestCase("Id pattern", "t", "Put a # in the id where the number goes")]
    [TestCase("How many", "0", "Add between 1 and 500 at a time")]
    [TestCase("How many", "501", "Add between 1 and 500 at a time")]
    [TestCase("First address", "0", "Addresses start at 1")]
    public async Task Each_problem_replaces_the_preview_and_disables_add(string label, string value, string problem) {
        var cut = await RenderAsync("turnouts");

        Type(cut, label, value);

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("table"), Is.Empty);
            Assert.That(cut.Find(".dcc-range-problem").TextContent.Trim(), Is.EqualTo(problem));
            var add = cut.FindAll("button").Single(b => b.TextContent.Trim().StartsWith("Add", StringComparison.Ordinal));
            Assert.That(add.HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public async Task Add_sends_one_batch_of_adds_with_the_choices_and_goes_to_the_list() {
        var cut = await RenderAsync("turnouts", "?return=%2Faccessories%2Fturnouts%3Farea%3DYard");
        Type(cut, "How many", "3");
        Type(cut, "First address", "10");
        Type(cut, "Area", "Yard");
        await ChooseAsync(cut, "Connection", "sim");
        await ChooseAsync(cut, "Start-up position", "thrown");

        await cut.InvokeAsync(() => Button(cut, "Add 3 turnouts").Click());

        Assert.That(_control.Calls.Count(c => c.Method == "EditAsync"), Is.EqualTo(1));
        var edits = SentEdits();
        Assert.That(edits.Select(e => e.GetType()), Is.All.EqualTo(typeof(ConfigEdit.Add)));
        var items = edits.Cast<ConfigEdit.Add>().Select(a => JsonSerializer.Deserialize<TurnoutConfig>(a.Item.GetRawText(), ApiJson.Options)!).ToList();
        Assert.That(items, Is.EqualTo(new[] {
            new TurnoutConfig("t1", "sim", 10, "thrown") { Area = "Yard" },
            new TurnoutConfig("t2", "sim", 11, "thrown") { Area = "Yard" },
            new TurnoutConfig("t3", "sim", 12, "thrown") { Area = "Yard" }
        }));
        cut.WaitForAssertion(() => Assert.That(Nav.Uri, Is.EqualTo("http://localhost/accessories/turnouts?area=Yard")), Wait);
        Assert.That(Notes().Select(n => n.Summary), Is.EqualTo(new[] { "3 turnouts added" }));
    }

    [Test]
    public async Task A_refusal_marks_each_clashing_row_with_its_own_message_and_adds_nothing() {
        const string duplicate = "duplicate id 't2'";
        const string clash = "turnout 't3': connection 'sim' address 12 is already turnout 'x'";
        const string general = "the layout has no connection called 'nce2'";
        _control.EditReply = EditResult.Refused([
            new ConfigMessage(duplicate, null, "t2"), new ConfigMessage(clash, "turnouts", "t3"), new ConfigMessage(general, null, null)
        ]);
        var cut = await RenderAsync("turnouts");
        Type(cut, "How many", "3");
        Type(cut, "First address", "10");

        await cut.InvokeAsync(() => Button(cut, "Add 3 turnouts").Click());

        cut.WaitForAssertion(() => Assert.That(RowMessages(cut, "t2"), Is.EqualTo(new[] { duplicate })), Wait);
        Assert.Multiple(() => {
            Assert.That(RowMessages(cut, "t3"), Is.EqualTo(new[] { clash }));
            Assert.That(RowMessages(cut, "t1"), Is.Empty);
            var alert = cut.Find("[role=alert]");
            Assert.That(alert.TextContent, Does.Contain("Not saved"));
            Assert.That(alert.TextContent, Does.Contain(general));
            Assert.That(alert.TextContent, Does.Not.Contain(duplicate), "a row's message is under its row, not repeated");
            Assert.That(Notes(), Is.Empty, "nothing is reported as added");
            Assert.That(Nav.Uri, Does.Contain("add/turnouts/range"), "the page stays");
            Assert.That(Rows(cut), Has.Count.EqualTo(3), "the preview stays");
        });
    }

    [Test]
    public async Task A_sensor_range_puts_the_first_number_into_number() {
        var cut = await RenderAsync("sensors");
        Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Add a range of sensors"));
            Assert.That(Field(cut, "Id pattern").GetAttribute("value"), Is.EqualTo("s#"));
        });
        Type(cut, "How many", "2");
        Type(cut, "First sensor number", "5");
        Assert.That(cut.FindAll("th").Select(t => t.TextContent), Is.EqualTo(new[] { "Id", "Sensor number", "Name" }));

        await cut.InvokeAsync(() => Button(cut, "Add 2 sensors").Click());

        var items = SentEdits().Cast<ConfigEdit.Add>().Select(a => JsonSerializer.Deserialize<SensorConfig>(a.Item.GetRawText(), ApiJson.Options)!).ToList();
        Assert.That(items, Is.EqualTo(new[] { new SensorConfig("s1", "nce", 5, null), new SensorConfig("s2", "nce", 6, null) }));
    }

    [Test]
    public async Task A_light_range_defaults_to_l_hash() {
        var cut = await RenderAsync("lights");
        Type(cut, "How many", "1");

        await cut.InvokeAsync(() => Button(cut, "Add 1 light").Click());

        var item = JsonSerializer.Deserialize<LightConfig>(((ConfigEdit.Add)SentEdits().Single()).Item.GetRawText(), ApiJson.Options);
        Assert.That(item, Is.EqualTo(new LightConfig("l1", "nce", 1)));
    }

    [Test]
    public async Task Another_kind_goes_to_its_list() {
        await RenderAsync("blocks");

        Assert.That(Nav.Uri, Is.EqualTo("http://localhost/accessories/blocks"));
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private List<NotificationMessage> Notes() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private static List<string[]> Rows(IRenderedComponent<AddRange> cut) =>
        cut.FindAll("tr.dcc-range-row").Select(r => r.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToArray()).ToList();

    private static List<string> RowMessages(IRenderedComponent<AddRange> cut, string id) =>
        cut.FindAll($"tr.dcc-range-messages[data-for='{id}'] li").Select(e => e.TextContent).ToList();

    private static IElement Field(IRenderedComponent<AddRange> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    private static void Type(IRenderedComponent<AddRange> cut, string label, string value) {
        var input = Field(cut, label);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    /// <summary>Picks <paramref name="value"/> in the drop-down labelled <paramref name="label"/>.</summary>
    private static async Task ChooseAsync(IRenderedComponent<AddRange> cut, string label, string value) {
        var l = cut.FindAll("label").First(e => e.TextContent.Trim() == label);
        var dropDown = cut.FindComponents<Radzen.Blazor.RadzenDropDown<string>>()
                          .Single(d => d.Find("[role=combobox]").GetAttribute("aria-labelledby") == l.GetAttribute("id"));
        await cut.InvokeAsync(() => dropDown.Instance.ValueChanged.InvokeAsync(value));
    }

    private static IElement Button(IRenderedComponent<AddRange> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private async Task<IRenderedComponent<AddRange>> RenderAsync(string kind, string query = "") {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo($"add/{kind}/range{query}");
        return _ctx.Render<AddRange>(p => {
            p.Add(c => c.Kind, kind);
            p.AddCascadingValue(_session!.State!);
        });
    }
}
