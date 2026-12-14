using System.Text.RegularExpressions;

namespace DCCRailway.Web.Shell;

/// <summary>
/// Where sign-in goes back to. The value comes from the address bar (<c>?return=</c>), so anyone can make a link with any value:
/// only a plain path on this app, written in a small safe alphabet, is taken; anything else goes to the home page. Never a
/// scheme (<c>javascript:</c>), another host (<c>//host</c>, <c>/\host</c>), or whitespace and control characters a browser
/// might strip into one of those.
/// </summary>
public static partial class ReturnAddress {
    // A single leading slash, then unreserved characters and slashes; optionally a query of the same plus = & %. No ':' anywhere,
    // so no scheme; \z, not $, so a trailing newline does not pass.
    [GeneratedRegex(@"^/[A-Za-z0-9\-._~/]*(\?[A-Za-z0-9\-._~/=&%]*)?\z")]
    private static partial Regex Allowed();

    /// <summary>The absolute address to go to: <paramref name="value"/> on this app when it is safe, else <paramref name="baseUri"/>.</summary>
    /// <param name="baseUri">The app's base address (NavigationManager.BaseUri), absolute, ending in '/'.</param>
    /// <param name="value">A path on the app, as "/status?x=1".</param>
    public static string Resolve(string baseUri, string? value) {
        var home = new Uri(baseUri, UriKind.Absolute);
        if (string.IsNullOrEmpty(value) || value.StartsWith("//", StringComparison.Ordinal) || !Allowed().IsMatch(value)) return home.AbsoluteUri;
        // Relative to the app's base (which may be a sub-path), not to the host's root.
        if (!Uri.TryCreate(home, value[1..], out var target)) return home.AbsoluteUri;
        var sameSite = target.Scheme == home.Scheme
                       && string.Equals(target.Authority, home.Authority, StringComparison.OrdinalIgnoreCase)
                       && target.AbsoluteUri.StartsWith(home.AbsoluteUri, StringComparison.Ordinal);
        return sameSite ? target.AbsoluteUri : home.AbsoluteUri;
    }
}
