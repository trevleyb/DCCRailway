using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using Microsoft.JSInterop;

namespace DCCRailway.Web.State;

/// <summary>The app's sounds (from the DCCPanelController iPad app), each a file in <c>wwwroot/sounds</c> named as the value in lower case.</summary>
public enum Sound {
    /// <summary>A turnout moved.</summary>
    Turnout,
    /// <summary>A light went on or off.</summary>
    Light,
    /// <summary>Track power went on or off.</summary>
    Power,
    /// <summary>The app showed an error.</summary>
    Error,
    /// <summary>Sounds were turned on.</summary>
    Start
}

/// <summary>Plays a sound on this device.</summary>
public interface ISoundPlayer {
    /// <summary>Plays <paramref name="sound"/>; one that cannot play (the page not touched yet, no audio) is skipped without a word.</summary>
    ValueTask PlayAsync(Sound sound);
}

/// <summary>The browser's audio, through <c>js/sounds.js</c>.</summary>
public sealed class BrowserSoundPlayer(IJSRuntime js) : ISoundPlayer, IAsyncDisposable {
    private const string Script = "./_content/DCCRailway.Web/js/sounds.js";
    private Task<IJSObjectReference>? _script;

    public async ValueTask PlayAsync(Sound sound) {
        try {
            var script = await (_script ??= js.InvokeAsync<IJSObjectReference>("import", Script).AsTask());
            await script.InvokeVoidAsync("play", sound.ToString().ToLowerInvariant());
        } catch (JSDisconnectedException) {
            // The page is going away.
        } catch (JSException) {
            _script = null; // the script could not load: try again next time
        }
    }

    public async ValueTask DisposeAsync() {
        if (_script is not { IsCompletedSuccessfully: true } loaded) return;
        try {
            await loaded.Result.DisposeAsync();
        } catch (JSDisconnectedException) {
        }
    }
}

/// <summary>Whether this device plays sounds, kept in its local storage under <see cref="Key"/>; on until turned off.</summary>
public sealed class SoundPrefs(IDeviceStore store) {
    public const string Key = "dcc.sounds";

    private Task? _loading;

    public bool On { get; private set; } = true;

    /// <summary>Raised when <see cref="On"/> changes.</summary>
    public event Action? Changed;

    /// <summary>Reads the choice from the device, once; later calls wait for the same read.</summary>
    public Task LoadAsync() => _loading ??= ReadAsync();

    private async Task ReadAsync() {
        var on = await store.GetAsync(Key) != "off";
        if (on == On) return;
        On = on;
        Changed?.Invoke();
    }

    public async Task SetAsync(bool on) {
        _loading ??= Task.CompletedTask; // a choice made here wins over a read still to come
        if (on != On) {
            On = on;
            Changed?.Invoke();
        }
        await store.SetAsync(Key, on ? null : "off");
    }
}

/// <summary>
/// What the railway did that has a sound, from one snapshot to the next: a turnout now at a known position it was not at, a light
/// now on or off when it was the other or not known, a connection's power now on or off when it was the other. Something first
/// seen, or becoming not known, has no sound: a layout loading or a link coming back is not the railway doing anything.
/// </summary>
public static class SoundCues {
    public static IReadOnlyList<Sound> Between(RailwaySnapshot? before, RailwaySnapshot? after) {
        if (before is null || after is null) return [];
        List<Sound> sounds = [];
        var turnouts = before.Turnouts.ToDictionary(t => t.Id, t => t.Position, StringComparer.Ordinal);
        if (after.Turnouts.Any(t => t.Position is DCCTurnoutState.Closed or DCCTurnoutState.Thrown
                                    && turnouts.TryGetValue(t.Id, out var was) && was != t.Position)) sounds.Add(Sound.Turnout);
        var lights = before.Lights.ToDictionary(l => l.Id, l => l.On, StringComparer.Ordinal);
        if (after.Lights.Any(l => l.On is { } on && lights.TryGetValue(l.Id, out var was) && was != on)) sounds.Add(Sound.Light);
        var power = before.Connections.ToDictionary(c => c.Id, c => c.Power, StringComparer.OrdinalIgnoreCase);
        if (after.Connections.Any(c => c.Power is { } on && power.TryGetValue(c.Id, out var was) && was is { } wasOn && wasOn != on)) sounds.Add(Sound.Power);
        return sounds;
    }
}
