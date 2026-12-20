using System.Text.Json;
using Bunit;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Editing;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>"Join heads": another signal's heads become this one's, after its own, and the other is removed, in one batch.</summary>
[TestFixture]
public class SignalJoinTests {
    private BunitContext _ctx = null!;
    private FakeControl? _control;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        await _ctx.DisposeAsync();
        if (_control is not null) await _control.DisposeAsync();
        _session = null;
        _control = null;
    }

    private static HeadConfig Head(string name, int address) => new(name, "lamp-outputs", "sim", null, null, new Dictionary<string, int> { ["red"] = address });

    private async Task<IRenderedComponent<SignalJoin>> RenderAsync(bool unsaved = false, EditResult? reply = null) {
        var s = FakeControl.SnapshotOf();
        MastConfig[] masts = [
            new("X1", "three-lamp", [Head("top", 1), Head("bottom", 2)]) { Name = "Exit 1" },
            new("X2", "three-lamp", [Head("top", 3), Head("lower", 4)]) { Name = "Exit 2" }
        ];
        s = s with { Config = s.Config with { SignalSystems = [SignalSystemPageTests.ThreeLamp()], Signals = masts } };
        _control = new FakeControl(s);
        if (reply is not null) _control.EditReply = reply;
        _session = await Sessions.ReadyAsync(_ctx, _control);
        return _ctx.Render<SignalJoin>(p => p.Add(c => c.SavedId, "X1").Add(c => c.Unsaved, unsaved).AddCascadingValue(_session.State!));
    }

    private static AngleSharp.Dom.IElement Join(IRenderedComponent<SignalJoin> cut) => cut.FindAll("button").Single(b => b.TextContent.Trim().StartsWith("Join", StringComparison.Ordinal));

    private IReadOnlyList<ConfigEdit> Sent() => (IReadOnlyList<ConfigEdit>)_control!.Calls.Single(c => c.Method == "EditAsync").Args[0]!;

    [Test]
    public async Task Joining_sends_one_batch_update_and_remove() {
        var cut = await RenderAsync();

        Assert.Multiple(() => {
            Assert.That(cut.FindAll("option").Select(o => o.TextContent.Trim()), Is.EqualTo(new[] { "X2, Exit 2" }));
            Assert.That(Join(cut).TextContent.Trim(), Is.EqualTo("Join X2 into X1"));
        });
        await cut.InvokeAsync(() => Join(cut).Click());

        var edits = Sent();
        Assert.Multiple(() => {
            Assert.That(edits, Has.Count.EqualTo(2));
            Assert.That(edits[1], Is.EqualTo(new ConfigEdit.Remove(ConfigKind.Signals, "X2")));
            var update = (ConfigEdit.Update)edits[0];
            Assert.That((update.Kind, update.Id), Is.EqualTo((ConfigKind.Signals, "X1")));
            var mast = JsonSerializer.Deserialize<MastConfig>(update.Item.GetRawText(), ApiJson.Options)!;
            Assert.That(mast.Heads.Select(h => (h.Name, h.Lamps!["red"])), Is.EqualTo(new[] { ("top", 1), ("bottom", 2), ("top-2", 3), ("lower", 4) }));
            Assert.That(mast.Name, Is.EqualTo("Exit 1"));
        });
        var note = _ctx.Services.GetRequiredService<NotificationService>().Messages.Single();
        Assert.That(note.Summary, Is.EqualTo("Signal X2 joined into X1"));
    }

    [Test]
    public async Task Heads_the_system_does_not_name_are_said_to_stay_dark() {
        var cut = await RenderAsync();

        Assert.That(cut.Find(".dcc-join-dark").TextContent.Trim(),
            Is.EqualTo("After joining, top-2 and lower stay dark: three-lamp names no head called that."));
    }

    [Test]
    public async Task A_refusal_says_why() {
        var cut = await RenderAsync(reply: EditResult.Refused(["signal 'B-end': slot 'nextSignal' is bound to signal 'X2', which does not exist"]));

        await cut.InvokeAsync(() => Join(cut).Click());

        Assert.That(cut.Find(".dcc-checker").TextContent, Does.Contain("slot 'nextSignal' is bound to signal 'X2'"));
    }

    [Test]
    public async Task Unsaved_changes_stop_join() {
        var cut = await RenderAsync(unsaved: true);

        Assert.Multiple(() => {
            Assert.That(Join(cut).HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find(".dcc-form-reason").TextContent.Trim(), Is.EqualTo("Save first"));
        });
    }

    [Test]
    public async Task No_other_signal_says_so() {
        var s = FakeControl.SnapshotOf();
        s = s with { Config = s.Config with { Signals = [new MastConfig("X1", "three-lamp", [Head("top", 1)])] } };
        _control = new FakeControl(s);
        _session = await Sessions.ReadyAsync(_ctx, _control);

        var cut = _ctx.Render<SignalJoin>(p => p.Add(c => c.SavedId, "X1").AddCascadingValue(_session.State!));

        Assert.That(cut.Find(".dcc-section-empty").TextContent.Trim(), Is.EqualTo("No other signals."));
    }
}
