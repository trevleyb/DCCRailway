using DCCRailway.Client;
using DCCRailway.Common.Types;
using DCCRailway.Service.Api;
using Radzen;

namespace DCCRailway.Web.State;

/// <summary>
/// One turnout's tap, as the Status chip and the panel's pieces share it. A tap sends the opposite position (from not known,
/// closed) and the turnout is "changing" until the server reports a new known position for it, the turnout is gone, the link is
/// not live, the call fails (reported as a notification with the server's words), or nothing has come
/// <see cref="NoEventTimeout"/> after the call returned. While changing, or while the link is not live, a tap sends nothing.
/// </summary>
/// <remarks>
/// Its owner runs it on the renderer: <c>invoke</c> is the component's <c>InvokeAsync</c>, and <c>changed</c> its
/// <c>StateHasChanged</c>, called on the renderer whenever what the owner shows may have changed.
/// </remarks>
public sealed class TurnoutFlight(RailwaySession session, NotificationService notifications, Func<Action, Task> invoke, Action changed) : IDisposable {
    private RailwayState? _state;
    private IDisposable? _watch;
    private DCCTurnoutState _from; // the position when the command in flight was sent
    private int _flight;           // counts the commands sent, so an old command's ending never ends a newer one
    private CancellationTokenSource? _timer;
    private bool _disposed;

    /// <summary>The turnout watched; empty until <see cref="Track"/>.</summary>
    public string TurnoutId { get; private set; } = "";

    /// <summary>
    /// How long after a command's call returned it waits for word of the turnout before it stops saying "changing". Twelve
    /// seconds: longer than the server's own 10-second wait for a turnout's feedback, so its verdict arrives first.
    /// </summary>
    public TimeSpan NoEventTimeout { get; set; } = TimeSpan.FromSeconds(12);

    /// <summary>Whether a command of ours is out and its answer has not come.</summary>
    public bool InFlight { get; private set; }

    /// <summary>A timeout is waiting to end the command in flight (for tests).</summary>
    internal bool HasPendingTimeout => _timer is not null;

    /// <summary>Whether a tap would send nothing now: changing, the link not live, or the turnout not there.</summary>
    public bool Inert => InFlight || _state is not { Link: LinkState.Live } || Read() is null;

    /// <summary>Watches <paramref name="turnoutId"/> on <paramref name="state"/>; a change of either ends any command in flight.</summary>
    public void Track(RailwayState state, string turnoutId) {
        if (ReferenceEquals(state, _state) && turnoutId == TurnoutId) return;
        _watch?.Dispose();
        EndFlight();
        _state = state;
        TurnoutId = turnoutId;
        _watch = state.Watch(new StateKey(StateKind.Turnout, turnoutId), OnTurnout);
    }

    /// <summary>The turnout as the railway has it now; null when it is not there (removed, or no snapshot yet).</summary>
    public TurnoutSnapshot? Read() {
        if (_state is null) return null;
        try {
            return _state.Snapshot.Turnouts.FirstOrDefault(t => t.Id == TurnoutId);
        } catch (InvalidOperationException ex) when (ex.Message == StateMirror.UnavailableText) {
            return null;
        }
    }

    public async Task TapAsync() {
        if (InFlight || _state is not { Link: LinkState.Live } || Read() is not { } turnout) return;
        var target = turnout.Position == DCCTurnoutState.Closed ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed;
        // Set before the first await, so a second tap arriving before this renders sends nothing.
        InFlight = true;
        _from = turnout.Position;
        var flight = ++_flight;
        var id = TurnoutId;
        var timeout = NoEventTimeout;
        try {
            await session.RunAsync(c => c.SetTurnoutAsync(id, target, CancellationToken.None));
        } catch (Exception ex) {
            if (flight == _flight) EndFlight();
            // Cancelled: the session or the page is going away, and there is nothing to tell. Disposed: nobody to tell.
            if (ex is OperationCanceledException || _disposed) return;
            notifications.Notify(new NotificationMessage { Severity = NotificationSeverity.Error, Summary = "Turnout " + id, Detail = ex.Message, Duration = 15000 });
            return;
        }
        // Still waiting for word of the turnout: give it NoEventTimeout, then show what the railway says.
        if (_disposed || !InFlight || flight != _flight) return;
        var timer = new CancellationTokenSource();
        _timer = timer;
        _ = ExpireAsync(flight, timeout, timer.Token);
    }

    private async Task ExpireAsync(int flight, TimeSpan timeout, CancellationToken ct) {
        try {
            await Task.Delay(timeout, ct);
        } catch (OperationCanceledException) {
            return;
        }
        await invoke(() => {
            if (_disposed || !InFlight || flight != _flight) return;
            EndFlight();
            changed();
        });
    }

    /// <summary>
    /// The turnout may have changed. A command in flight has its answer when the server reports a new known position for this
    /// turnout, or when the turnout is gone, or the link is not live (a link change comes as everything). Not an answer: an event
    /// about it that leaves the position as it was (such as the raw command the server publishes first); the position becoming
    /// not known (a turnout with feedback is not known while its points travel, and a tap then would reverse the move); something
    /// about everything (an edit, a restart). A move that never resolves ends at <see cref="NoEventTimeout"/>.
    /// </summary>
    private void OnTurnout(Wake why) => _ = invoke(() => {
        if (_disposed) return;
        if (InFlight) {
            var turnout = Read();
            var answered = turnout is null || _state is not { Link: LinkState.Live }
                           || (why == Wake.Item && turnout.Position != DCCTurnoutState.Unknown && turnout.Position != _from);
            if (answered) EndFlight();
        }
        changed();
    });

    private void EndFlight() {
        InFlight = false;
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
    }

    public void Dispose() {
        _disposed = true;
        _watch?.Dispose();
        _watch = null;
        EndFlight();
    }
}
