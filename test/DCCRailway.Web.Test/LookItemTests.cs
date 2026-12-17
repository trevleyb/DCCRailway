using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Pages;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test;

/// <summary>A throttle look's page in Settings: its cab, notches, brake rate and controls, saved as one edit.</summary>
[TestFixture]
public class LookItemTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        var s = FakeControl.SnapshotOf(defaultThrottleConnection: "sim");
        _control = new FakeControl(s with { Config = s.Config with { Throttles = [new ThrottleConfig("club", "Club diesel", ThrottleLooks.Diesel) { Notches = 6 }] } });
        _session = null;
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    [Test]
    public async Task A_new_look_is_saved_as_an_add() {
        var cut = await RenderAsync("add/looks");

        Type(cut, "Id", "club2");
        Type(cut, "Name", "Club diesel 2");
        Act(() => Field(cut, "Cab").Change(ThrottleLooks.Diesel));
        cut.Eventually(() => Assert.That(HasLabel(cut, "Notches"), Is.True), Wait);
        Type(cut, "Notches", "6");
        Type(cut, "Brake rate (speed steps a second)", "30");
        Act(() => Box(cut, "Bell").Change(false));
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
        var edit = SentEdits().Single();
        Assert.That(edit, Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)edit).Kind, Is.EqualTo(ConfigKind.Throttles));
        var sent = Sent();
        Assert.That((sent.Id, sent.Name, sent.Cab, sent.Notches, sent.BrakeRate), Is.EqualTo(("club2", "Club diesel 2", "diesel", (int?)6, (int?)30)));
        Assert.That(sent.Controls, Is.EqualTo(new[] { "speed", "direction", "stop", "functions", "brake", "horn" }));
    }

    [Test]
    public async Task Diesel_only_fields_show_only_for_a_diesel() {
        var cut = await RenderAsync("add/looks");
        Type(cut, "Id", "plain");
        Type(cut, "Name", "Plain");

        Assert.That(new[] { "Notches", "Brake rate (speed steps a second)", "Brake", "Horn", "Bell" }.Where(l => HasLabel(cut, l)), Is.Empty);
        Act(() => Field(cut, "Cab").Change(ThrottleLooks.Diesel));
        cut.Eventually(() => Assert.That(new[] { "Notches", "Brake rate (speed steps a second)", "Brake", "Horn", "Bell" }.All(l => HasLabel(cut, l)), Is.True), Wait);
        Type(cut, "Notches", "4");
        Act(() => Field(cut, "Cab").Change(ThrottleLooks.Simple));
        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(_control.Calls.Any(c => c.Method == "EditAsync"), Is.True), Wait);
        var sent = Sent();
        Assert.That((sent.Cab, sent.Notches, sent.BrakeRate, sent.Controls), Is.EqualTo(("simple", (int?)null, (int?)null, (IReadOnlyList<string>?)null)),
            "a simple look keeps no diesel values, and the cab's own controls are saved as none");
    }

    [Test]
    public async Task Stop_is_always_on() {
        var cut = await RenderAsync("settings/looks/club");

        var stop = Box(cut, "Stop (always shown)");
        Assert.That(stop.HasAttribute("checked") || stop.GetAttribute("checked") is not null, Is.True);
        Assert.That(stop.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task The_checker_s_refusal_is_shown() {
        _control.EditReply = EditResult.Refused([new ConfigMessage("look 'simple': the id 'simple' is a built-in look", "throttles", "simple")]);
        var cut = await RenderAsync("add/looks");
        Type(cut, "Id", "simple");
        Type(cut, "Name", "Mine");

        await SaveAsync(cut);

        cut.Eventually(() => Assert.That(cut.Markup, Does.Contain("the id &#x27;simple&#x27; is a built-in look").Or.Contain("the id 'simple' is a built-in look")), Wait);
    }

    [Test]
    public async Task Remove_says_what_it_does() {
        var cut = await RenderAsync("settings/looks/club");

        Act(() => Button(cut, "Remove look").Click());

        cut.Eventually(() => Assert.That(cut.Find(".dcc-confirm-bar .dcc-confirm-detail").TextContent.Trim(),
            Is.EqualTo("Phones using this look go back to Simple.")), Wait);
    }

    // ---- helpers

    private BunitNavigationManager Nav => (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();

    private IReadOnlyList<ConfigEdit> SentEdits() => (IReadOnlyList<ConfigEdit>)_control.Calls.Last(c => c.Method == "EditAsync").Args[0]!;

    private ThrottleConfig Sent() => JsonSerializer.Deserialize<ThrottleConfig>(SentEdits().Last() switch {
        ConfigEdit.Add a    => a.Item.GetRawText(),
        ConfigEdit.Update u => u.Item.GetRawText(),
        var e               => throw new AssertionException(e.ToString())
    }, ApiJson.Options)!;

    private static bool HasLabel(IRenderedComponent<LookItem> cut, string label) => cut.FindAll("label").Any(e => e.TextContent.Trim() == label);

    private static IElement Field(IRenderedComponent<LookItem> cut, string label) {
        var l = cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label) ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    /// <summary>A checkbox by its label's text (the label wraps it).</summary>
    private static IElement Box(IRenderedComponent<LookItem> cut, string label) =>
        cut.FindAll("label").FirstOrDefault(e => e.TextContent.Trim() == label)?.QuerySelector("input[type=checkbox]")
        ?? throw new AssertionException($"no checkbox '{label}' in {cut.Markup}");

    private static void Type(IRenderedComponent<LookItem> cut, string label, string value) {
        Act(() => {
            var input = Field(cut, label);
            try {
                input.Input(value);
            } catch (MissingEventHandlerException) {
                input.Change(value);
            }
        });
    }

    private static IElement Button(IRenderedComponent<LookItem> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    private static async Task SaveAsync(IRenderedComponent<LookItem> cut) {
        IElement? save = null;
        cut.Eventually(() => {
            save = Button(cut, "Save");
            Assert.That(save.HasAttribute("disabled"), Is.False, "Save is enabled");
        }, Wait);
        await cut.InvokeAsync(() => save!.Click());
    }

    private async Task<IRenderedComponent<LookItem>> RenderAsync(string address) {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        Nav.NavigateTo(address);
        var parts = address.Split('?')[0].Trim('/').Split('/');
        var id = parts[0] == "add" ? null : Uri.UnescapeDataString(parts[2]);
        var cut = _ctx.Render<LookItem>(p => {
            if (id is not null) p.Add(c => c.Id, id);
            p.AddCascadingValue(_session!.State!);
        });
        cut.Eventually(() => Assert.That(HasLabel(cut, "Id"), Is.True), Wait);
        return cut;
    }
}
