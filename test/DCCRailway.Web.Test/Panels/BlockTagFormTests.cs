using Bunit;
using DCCRailway.Web.Components.Panels;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Panels.PanelFixtures;

namespace DCCRailway.Web.Test.Panels;

/// <summary>The small form a tap on a block's track opens: the block's state, and its train tag to set or clear.</summary>
[TestFixture]
public class BlockTagFormTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession _session = null!;
    private int _closed;

    [SetUp]
    public async Task SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _control = new FakeControl(Railway([]));
        _session = await Sessions.ReadyAsync(_ctx, _control);
        _closed = 0;
    }

    [TearDown]
    public async Task TearDown() {
        await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public void It_names_the_block_its_state_and_its_tag() {
        var cut = Render("A");

        Assert.Multiple(() => {
            Assert.That(cut.Find("h3").TextContent, Is.EqualTo("Block A"));
            Assert.That(cut.Find(".dcc-tag-state").TextContent, Is.EqualTo("occupied, train 4472"));
            Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("4472"));
            Assert.That(cut.Find("[role='dialog']").GetAttribute("aria-label"), Is.EqualTo("Block A"));
        });
    }

    private async Task WithTrainsAsync(params DCCRailway.Service.Config.TrainConfig[] trains) {
        var r = _control.State;
        _control.State = r with { Config = r.Config with { Trains = trains } };
        await _control.RaiseAsync(new DCCRailway.Service.Config.ConfigChanged(new HashSet<string> { "trains" }, []));
        Assert.That(() => _session.State!.Snapshot?.Config.Trains?.Count, Is.EqualTo(trains.Length).After(5000, 10));
    }

    [Test]
    public void A_trains_tag_is_its_name_or_id_in_12_characters() {
        Assert.Multiple(() => {
            Assert.That(TrainTag.Of(new("local", [], []) { Name = "Local" }), Is.EqualTo("Local"));
            Assert.That(TrainTag.Of(new("cn-401", [], []) { Name = "Montreal–Toronto overnight" }), Is.EqualTo("cn-401"));
            Assert.That(TrainTag.Of(new("a-very-long-id", [], []) { Name = "Another long name" }), Is.EqualTo("Another long"));
            Assert.That(TrainTag.Of(new("a-very-long-id", [], [])), Is.EqualTo("a-very-long-"));
        });
    }

    [Test]
    public async Task Choosing_a_train_fills_the_tag_and_set_tag_sends_it() {
        await WithTrainsAsync(new("local", ["gp9"], []) { Name = "Local" }, new("cn-401", [], []) { Name = "Montreal–Toronto overnight" });
        var cut = Render("B");

        var select = cut.Find("select");
        Assert.That(select.QuerySelectorAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "None", "Local", "Montreal–Toronto overnight" }));
        select.Change("cn-401");
        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("cn-401"));
        Button(cut, "Set tag").Click();

        Assert.That(() => _closed, Is.EqualTo(1).After(5000, 10));
        Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("SetBlockTagAsync", new object?[] { "B", "cn-401" }) }));
    }

    [Test]
    public async Task Typing_over_a_chosen_trains_tag_chooses_none() {
        await WithTrainsAsync(new DCCRailway.Service.Config.TrainConfig("local", ["gp9"], []) { Name = "Local" });
        var cut = Render("B");

        cut.Find("select").Change("local");
        cut.Find("input").Input("D7");

        Assert.That(cut.Find("select option[selected]").TextContent.Trim(), Is.EqualTo("None"));
    }

    [Test]
    public async Task A_train_added_while_the_form_is_open_can_be_chosen() {
        var cut = Render("B");
        Assert.That(cut.FindAll("select"), Is.Empty);

        await WithTrainsAsync(new DCCRailway.Service.Config.TrainConfig("local", ["gp9"], []) { Name = "Local" });

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("select option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "None", "Local" })), TimeSpan.FromSeconds(5));
    }

    [Test]
    public void No_trains_means_no_train_choice() =>
        Assert.That(Render("B").FindAll("select"), Is.Empty);

    [Test]
    public void Set_tag_sends_the_text_and_closes() {
        var cut = Render("B");

        cut.Find("input").Input("  D7  ");
        Button(cut, "Set tag").Click();

        Assert.That(() => _closed, Is.EqualTo(1).After(5000, 10));
        Assert.That(_control.Calls.Select(c => (c.Method, c.Args)), Is.EqualTo(new[] { ("SetBlockTagAsync", new object?[] { "B", "D7" }) }));
    }

    [Test]
    public void Clear_tag_sends_null() {
        var cut = Render("A");

        Button(cut, "Clear tag").Click();

        Assert.That(() => _closed, Is.EqualTo(1).After(5000, 10));
        Assert.That(_control.Calls.Single().Args, Is.EqualTo(new object?[] { "A", null }));
    }

    [Test]
    public void The_input_takes_at_most_12_characters() =>
        Assert.That(Render("A").Find("input").GetAttribute("maxlength"), Is.EqualTo("12"));

    [Test]
    public void Close_sends_nothing() {
        var cut = Render("A");

        Button(cut, "Close").Click();

        Assert.Multiple(() => {
            Assert.That(_closed, Is.EqualTo(1));
            Assert.That(_control.Calls, Is.Empty);
        });
    }

    [Test]
    public void A_refusal_is_a_notification_and_the_form_stays() {
        _control.OnCall = _ => throw new InvalidOperationException("tag must be at most 12 characters");
        var cut = Render("A");

        Button(cut, "Set tag").Click();

        cut.WaitForAssertion(() => Assert.That(Notifications(), Has.Count.EqualTo(1)), Wait);
        Assert.Multiple(() => {
            Assert.That(Notifications()[0].Summary, Is.EqualTo("Block A"));
            Assert.That(Notifications()[0].Detail, Is.EqualTo("tag must be at most 12 characters"));
            Assert.That(_closed, Is.Zero);
        });
    }

    private IRenderedComponent<BlockTagForm> Render(string block) =>
        _ctx.Render<BlockTagForm>(p => p.Add(c => c.BlockId, block).Add(c => c.OnClose, () => _closed++).AddCascadingValue(_session.State!));

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<BlockTagForm> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text);

    private IReadOnlyList<NotificationMessage> Notifications() => _ctx.Services.GetRequiredService<NotificationService>().Messages.ToList();
}
