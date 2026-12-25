using Bunit;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Web.Shell;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Radzen;

namespace DCCRailway.Web.Test;

/// <summary>Sounds: when each plays (SoundCues), the device's choice (SoundPrefs), and the shell's player (SoundCuesHost).</summary>
[TestFixture]
public class SoundsTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Records what would have played.</summary>
    private sealed class FakePlayer : ISoundPlayer {
        private readonly List<Sound> _played = [];

        public IReadOnlyList<Sound> Played { get { lock (_played) return [.. _played]; } }

        public ValueTask PlayAsync(Sound sound) {
            lock (_played) _played.Add(sound);
            return ValueTask.CompletedTask;
        }
    }

    private static RailwaySnapshot Railway(DCCTurnoutState t1 = DCCTurnoutState.Closed, bool? light = false, bool? power = true) {
        var s = FakeControl.SnapshotOf(connections: [new ConnectionConfig { Id = "nce", Plugin = "NCEPowerCab" }],
            turnouts: [new TurnoutConfig("t1", "nce", 12)], lights: [new LightConfig("l1", "nce", 40, false)]);
        return s with {
            Turnouts = [new TurnoutSnapshot("t1", "nce", 12, null, t1)],
            Lights = [new LightSnapshot("l1", "nce", 40, light)],
            Connections = [new ConnectionSnapshot("nce", "NCEPowerCab", ConnectionState.Connected, power, null)]
        };
    }

    // ---- when each sound plays

    [Test]
    public void A_turnout_moving_is_a_click() {
        Assert.Multiple(() => {
            Assert.That(SoundCues.Between(Railway(DCCTurnoutState.Closed), Railway(DCCTurnoutState.Thrown)), Is.EqualTo(new[] { Sound.Turnout }));
            Assert.That(SoundCues.Between(Railway(DCCTurnoutState.Unknown), Railway(DCCTurnoutState.Closed)), Is.EqualTo(new[] { Sound.Turnout }), "set for the first time");
            Assert.That(SoundCues.Between(Railway(DCCTurnoutState.Closed), Railway(DCCTurnoutState.Unknown)), Is.Empty, "becoming not known is silent");
        });
    }

    [Test]
    public void A_light_and_track_power_have_their_own_sounds() {
        Assert.Multiple(() => {
            Assert.That(SoundCues.Between(Railway(light: false), Railway(light: true)), Is.EqualTo(new[] { Sound.Light }));
            Assert.That(SoundCues.Between(Railway(power: true), Railway(power: false)), Is.EqualTo(new[] { Sound.Power }));
            Assert.That(SoundCues.Between(Railway(power: null), Railway(power: true)), Is.Empty, "power first learned is not a change");
        });
    }

    [Test]
    public void Nothing_changing_or_no_railway_is_silent() {
        Assert.Multiple(() => {
            Assert.That(SoundCues.Between(Railway(), Railway()), Is.Empty);
            Assert.That(SoundCues.Between(null, Railway()), Is.Empty);
            Assert.That(SoundCues.Between(FakeControl.SnapshotOf(), Railway(DCCTurnoutState.Thrown)), Is.Empty, "a turnout first seen (a layout loading) is silent");
        });
    }

    // ---- the device's choice

    [Test]
    public async Task Sounds_are_on_until_this_device_turns_them_off() {
        var store = new FakeDeviceStore();
        var prefs = new SoundPrefs(store);
        await prefs.LoadAsync();
        Assert.That(prefs.On, Is.True);

        await prefs.SetAsync(false);
        Assert.That(store.Values[SoundPrefs.Key], Is.EqualTo("off"));
        var again = new SoundPrefs(store);
        await again.LoadAsync();
        Assert.That(again.On, Is.False);

        await again.SetAsync(true);
        Assert.That(store.Values, Does.Not.ContainKey(SoundPrefs.Key));
    }

    // ---- the shell's player

    private BunitContext _ctx = null!;
    private FakeControl _control = null!;
    private FakePlayer _player = null!;
    private FakeDeviceStore _store = null!;
    private RailwaySession? _session;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddRadzenComponents();
        _player = new FakePlayer();
        _store = new FakeDeviceStore();
        _ctx.Services.AddSingleton<ISoundPlayer>(_player);
        _ctx.Services.AddSingleton(new SoundPrefs(_store));
        _control = new FakeControl(Railway());
    }

    [TearDown]
    public async Task TearDown() {
        if (_session is not null) await _session.DisposeAsync();
        _session = null;
        await _ctx.DisposeAsync();
        await _control.DisposeAsync();
    }

    private async Task<IRenderedComponent<SoundCuesHost>> RenderAsync() {
        _session ??= await Sessions.ReadyAsync(_ctx, _control);
        var cut = _ctx.Render<SoundCuesHost>(p => p.Add(c => c.State, _session.State));
        return cut;
    }

    private async Task MoveTurnoutAsync() {
        _control.State = Railway(DCCTurnoutState.Thrown);
        await _control.RaiseAsync(new TurnoutChanged("nce", 12, DCCTurnoutState.Thrown));
    }

    [Test]
    public async Task The_shell_clicks_when_the_server_says_a_turnout_moved() {
        var cut = await RenderAsync();
        await MoveTurnoutAsync();
        cut.WaitForAssertion(() => Assert.That(_player.Played, Is.EqualTo(new[] { Sound.Turnout })), Wait);
    }

    [Test]
    public async Task With_sounds_off_nothing_plays() {
        _store.Values[SoundPrefs.Key] = "off";
        await RenderAsync();
        await MoveTurnoutAsync();
        _ctx.Services.GetRequiredService<NotificationService>().Notify(NotificationSeverity.Error, "Turnout t1 did not move", "");
        await Task.Delay(200);
        Assert.That(_player.Played, Is.Empty);
    }

    [Test]
    public async Task An_error_the_app_shows_plays_the_warning_sound_and_a_success_does_not() {
        var cut = await RenderAsync();
        var notifications = _ctx.Services.GetRequiredService<NotificationService>();
        notifications.Notify(NotificationSeverity.Success, "Saved", "");
        notifications.Notify(NotificationSeverity.Error, "Stop all failed", "no connection");
        cut.WaitForAssertion(() => Assert.That(_player.Played, Is.EqualTo(new[] { Sound.Error })), Wait);
    }
}
