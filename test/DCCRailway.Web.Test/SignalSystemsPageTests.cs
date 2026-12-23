using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>The signal systems list and a rule book's text page.</summary>
[TestFixture]
public class SignalSystemsPageTests {
    private const string DemoText = "book \"demo\"\nstop \"Stop\"\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = FakeControl.SnapshotOf();
        _control = new FakeControl(s with {
            Config = s.Config with {
                SignalSystems = [SignalSystemPageTests.ThreeLamp()],
                Signals = [new MastConfig("D-end", "three-lamp", []), new MastConfig("A-end", "demo", [])]
            }
        }) {
            Catalog = new SignalCatalog([
                new SignalSystemInfo("three-lamp", false, ["Clear", "Approach", "Stop"], [], []),
                new SignalSystemInfo("demo", true, ["Clear", "Approach", "Stop"], [], [new PatternInfo("block-signal", []), new PatternInfo("turnout-signal", [])]),
                new SignalSystemInfo("broken", true, [], [], [], "line 3: expected '='")
            ]),
            RuleBooks = { ["demo"] = DemoText }
        };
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

    [Test]
    public async Task It_lists_systems_and_rule_books_with_counts() {
        var cut = await RenderAsync<SignalSystems>("signal-systems");

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.FindAll(".dcc-systems tbody tr").Select(Row), Is.EqualTo(new[] { "three-lamp | 3 aspects | 1 signal" }));
            Assert.That(cut.FindAll(".dcc-systems thead th").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Name", "Aspects", "Used by" }));
            Assert.That(cut.Find(".dcc-systems a").GetAttribute("href"), Is.EqualTo("signal-systems/three-lamp"));
            Assert.That(cut.FindAll(".dcc-rule-books tbody tr").Select(Row),
                Is.EqualTo(new[] { "demo | 3 aspects | 2 patterns | 1 signal", "broken | Could not be read: line 3: expected '='" }));
            Assert.That(cut.Find(".dcc-rule-books a").GetAttribute("href"), Is.EqualTo("rule-books/demo"));
            Assert.That(cut.FindAll(".dcc-ptitle a").Single(a => a.TextContent.Trim() == "+ Add a signal system").GetAttribute("href"), Is.EqualTo("add/signal-systems"));
        }));
    }

    [Test]
    public async Task A_rule_book_opens_with_its_text() {
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Rule book demo"));
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Is.EqualTo(DemoText));
            Assert.That(cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Markup, Does.Contain("Nothing changed"));
        }));
    }

    [Test]
    public async Task Saving_a_rule_book_sends_its_text() {
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("textarea"), Has.Count.EqualTo(1)));

        cut.Find("textarea").Input(DemoText + "# more\n");
        await cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click());

        var edit = ((IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!).Single();
        Assert.That(edit, Is.EqualTo(new ConfigEdit.SetRuleBook("demo", DemoText + "# more\n")));
    }

    [Test]
    public async Task A_saved_rule_book_says_so_with_its_warnings() {
        _control.EditReply = new EditResult(true, [], ["signal 'A-end' now shows Approach"]);
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("textarea"), Has.Count.EqualTo(1)));

        cut.Find("textarea").Input(DemoText + "# more\n");
        await cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click());

        var note = _ctx.Services.GetRequiredService<NotificationService>().Messages.Single();
        Assert.Multiple(() => {
            Assert.That(note.Summary, Is.EqualTo("Rule book demo saved"));
            Assert.That(note.Detail, Does.Contain("signal 'A-end' now shows Approach"));
        });
    }

    [Test]
    public async Task The_book_shows_each_patterns_table() {
        _control.RuleTable = new RuleTableResult(["next", "nextSignal"], [
            new RuleTableRow(["occupied", "-"], "Stop", 9), new RuleTableRow(["free", "Stop"], "Approach", 10)
        ], [new RuleTableRow(["free", "Clear"], "Stop", null)], [], false);
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("table.dcc-rule-table caption").Select(c => c.TextContent.Trim()),
            Is.EqualTo(new[] { "block-signal", "turnout-signal" })), Wait);
        var table = cut.FindAll("table.dcc-rule-table")[0];
        Assert.Multiple(() => {
            Assert.That(table.QuerySelectorAll("th").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "next", "nextSignal", "Aspect" }));
            Assert.That(table.QuerySelectorAll("tbody tr")[1].TextContent, Does.Contain("Approach"));
            Assert.That(cut.Find(".dcc-rule-uncovered").TextContent, Does.Contain("No rule covers: next free, nextSignal Clear"));
            Assert.That(cut.Find(".dcc-rule-tables .dcc-field-help").TextContent.Trim(), Is.EqualTo("In the tables, - means any value and ? means not known."));
        });
    }

    [Test]
    public async Task Add_to_the_text_appends_the_pattern() {
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-rule-guide"), Has.Count.EqualTo(1)), Wait);
        var name = cut.FindAll("label").Single(l => l.TextContent.Trim() == "Pattern name");
        cut.Find($"[id='{name.GetAttribute("for")}']").Input("yard-exit");

        Assert.That(cut.Find("pre.dcc-rule-preview").TextContent, Does.StartWith("pattern yard-exit(next, nextSignal)"));
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Add to the text").Click();

        Assert.Multiple(() => {
            Assert.That(cut.Find("textarea").GetAttribute("value"), Does.StartWith(DemoText + "\npattern yard-exit(next, nextSignal)\n"));
            Assert.That(cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public async Task A_name_already_in_the_book_is_refused() {
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".dcc-rule-guide"), Has.Count.EqualTo(1)), Wait);
        var name = cut.FindAll("label").Single(l => l.TextContent.Trim() == "Pattern name");
        cut.Find($"[id='{name.GetAttribute("for")}']").Input("block-signal");

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("button").Single(b => b.TextContent.Trim() == "Add to the text").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find(".dcc-rule-guide .dcc-form-reason").TextContent.Trim(), Is.EqualTo("the book already has a pattern called block-signal"));
        });
    }

    [Test]
    public async Task A_refused_rule_book_keeps_the_text_and_says_why() {
        _control.EditReply = EditResult.Refused(["rule book 'demo' line 3: expected '='"]);
        var cut = await RenderAsync<RuleBookPage>("rule-books/demo", p => p.Add(c => c.Name, "demo"));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("textarea"), Has.Count.EqualTo(1)));

        cut.Find("textarea").Input("book \"demo\"\nbroken");
        await cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click());

        cut.WaitForAssertion(() => Assert.Multiple(() => {
            Assert.That(cut.Markup, Does.Contain("line 3: expected"));
            Assert.That(cut.Find("textarea").GetAttribute("value") ?? cut.Find("textarea").TextContent, Is.EqualTo("book \"demo\"\nbroken"));
        }));
    }

    [Test]
    public async Task An_unknown_rule_book_says_so() {
        var cut = await RenderAsync<RuleBookPage>("rule-books/nope", p => p.Add(c => c.Name, "nope"));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("There is no rule book called nope.")));
    }

    private static string Row(AngleSharp.Dom.IElement tr) => string.Join(" | ", tr.QuerySelectorAll("td").Select(td => td.TextContent.Trim()));
}
