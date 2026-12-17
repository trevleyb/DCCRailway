using Microsoft.AspNetCore.Components;

namespace DCCRailway.Web.State;

/// <summary>
/// A token carried in the link (<c>http://host:port/#token=…</c>, as a "Connect a phone" code gives it). The part after <c>#</c>
/// never reaches the server, so the token stays out of its log; the app keeps it, then takes it off the address bar.
/// </summary>
public static class AddressToken {
    /// <summary>
    /// With a non-empty <c>token=</c> in the address's fragment: stores its value (replacing any kept), goes to the same address
    /// without the fragment (replacing the history entry) and returns true. Otherwise changes nothing and returns false.
    /// </summary>
    public static async Task<bool> TakeAsync(NavigationManager nav, ITokenStore tokens) {
        ArgumentNullException.ThrowIfNull(nav);
        ArgumentNullException.ThrowIfNull(tokens);
        var hash = nav.Uri.IndexOf('#');
        if (hash < 0) return false;
        string? token = null;
        foreach (var pair in nav.Uri[(hash + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)) {
            var parts = pair.Split('=', 2);
            if (parts is ["token", var value]) token = Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        if (string.IsNullOrEmpty(token)) return false;
        await tokens.SetAsync(token);
        nav.NavigateTo(nav.Uri[..hash], replace: true);
        return true;
    }
}
