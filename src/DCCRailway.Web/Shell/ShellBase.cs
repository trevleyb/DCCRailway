using DCCRailway.Web.State;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DCCRailway.Web.Shell;

/// <summary>
/// What every shell does, the full app's (<see cref="MainLayout"/>) and the throttle app's (<see cref="ThrottleLayout"/>): it
/// takes a token from the link (<see cref="AddressToken"/>), starts the session, says why there is no page yet, and sends a page
/// that needs a token to sign in (and back afterwards).
/// </summary>
public abstract class ShellBase : LayoutComponentBase, IDisposable {
    private const string SignInPath = "sign-in";
    private const string DrivePath = "drive";

    [Inject] protected RailwaySession Session { get; set; } = null!;

    [Inject] protected NavigationManager Nav { get; set; } = null!;

    [Inject] private ILogger<ShellBase> Logger { get; set; } = null!;

    [Inject] private IServiceProvider Services { get; set; } = null!;

    /// <summary>Set when starting the session failed in a way it could not report itself.</summary>
    private string? _startFailure;

    /// <summary>The page shown is the sign-in page (the router matches routes in any case, so this does too).</summary>
    protected bool OnSignIn => string.Equals(PathOf(Nav.ToBaseRelativePath(Nav.Uri)), SignInPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>The railway, when the session is ready; null otherwise.</summary>
    protected RailwayState? Ready => Session.Status == SessionStatus.Ready ? Session.State : null;

    private bool ShowsPage => OnSignIn || Ready is not null;

    /// <summary>What to say while there is no page to show; null when there is one.</summary>
    protected string? Waiting =>
        ShowsPage ? null
        : _startFailure ?? (Session.Status == SessionStatus.ServerUnreachable ? Session.Message : "Connecting");

    protected override void OnInitialized() {
        Session.Changed += OnChanged;
        _ = StartAsync();
    }

    // After every navigation as well as on the first render: a page that needs the railway, with no token, goes to sign in.
    protected override void OnParametersSet() => GoToSignInIfAsked();

    private async Task StartAsync() {
        try {
            // A token in the link first, so the session starts with it. (A host with no token store, a test's, has none to take.)
            if (Services.GetService<ITokenStore>() is { } tokens) await AddressToken.TakeAsync(Nav, tokens);
            await Session.StartAsync(CancellationToken.None);
        } catch (ObjectDisposedException) {
            // the app is closing
        } catch (Exception ex) {
            // The session reports its own failures as a status; this is anything it could not.
            Logger.LogError(ex, "Starting the session failed: {Reason}", ex.Message);
            await InvokeAsync(() => {
                _startFailure = "Something went wrong while connecting. Reload the page to try again.";
                StateHasChanged();
            });
        }
    }

    private void OnChanged() => _ = InvokeAsync(() => {
        GoToSignInIfAsked();
        StateHasChanged();
    });

    private void GoToSignInIfAsked() {
        // Review I3: on the throttle port the driver page is the only page (a sign-in's default home, a link to "/", a bookmark).
        if (Session.DriverOnly && !OnSignIn && PathOf(Nav.ToBaseRelativePath(Nav.Uri)) is var here
            && !string.Equals(here, DrivePath, StringComparison.OrdinalIgnoreCase)) {
            Nav.NavigateTo(DrivePath);
            return;
        }
        if (Session.Status != SessionStatus.NeedsToken || OnSignIn) return;
        var asked = "/" + Nav.ToBaseRelativePath(Nav.Uri);
        Nav.NavigateTo(asked == "/" ? SignInPath : SignInPath + "?return=" + Uri.EscapeDataString(asked));
    }

    private static string PathOf(string relative) => relative.Split('?', '#')[0].TrimEnd('/');

    public void Dispose() {
        Session.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
