namespace DCCRailway.Web.Shell;

/// <summary>The app's sections, in the sidebar's order (2026-12-23 refresh). Every page belongs to one.</summary>
public enum Section { Run, Status, Throttle, Routes, Accessories, Panels, Roster, Connections, Layouts, Settings }

/// <summary>Each section's address and words, which section a page belongs to, and its icon.</summary>
public static class Sections {
    /// <summary>Every section in the sidebar's order: its address relative to the app, and its words.</summary>
    public static readonly IReadOnlyList<(Section Section, string Href, string Text)> All = [
        (Section.Run, "run", "Run trains"), (Section.Status, "status", "Status"), (Section.Throttle, "throttle", "Throttle"),
        (Section.Routes, "routes", "Routes"), (Section.Accessories, "accessories", "Accessories"), (Section.Panels, "panels", "Panels"),
        (Section.Roster, "roster", "Roster"),
        (Section.Connections, "connections", "Connections"), (Section.Layouts, "layouts", "Layouts"), (Section.Settings, "settings", "Settings"),
    ];

    /// <summary>The sections under "Set up" in the sidebar.</summary>
    public static bool IsSetUp(Section section) => section is Section.Connections or Section.Layouts or Section.Settings;

    /// <summary>The section a page belongs to, by its address relative to the app (query ignored): a list's items and its Add page
    /// belong to the list; rolling stock and trains to the Roster; signal systems and rule books to Accessories; lines, looks and
    /// styles to Settings; a panel and its editor to Panels. Null for the home page.</summary>
    public static Section? Of(string relativePath) {
        var path = relativePath.Split('?', '#')[0].Trim('/');
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var first = parts[0] == "add" && parts.Length > 1 ? parts[1] : parts[0];
        return first switch {
            "run" => Section.Run,
            "status" => Section.Status,
            "throttle" => Section.Throttle,
            "routes" => Section.Routes,
            "accessories" or "turnouts" or "lights" or "sensors" or "blocks" or "signals" or "turntables" or "signal-systems" or "rule-books" => Section.Accessories,
            "roster" or "locos" or "stock" or "trains" => Section.Roster,
            "connections" => Section.Connections,
            "layouts" => Section.Layouts,
            "panels" => Section.Panels,
            "settings" or "lines" or "looks" or "styles" => Section.Settings,
            _ => null,
        };
    }

    /// <summary>The section's icon: the inside of a 24 × 24 SVG, drawn in currentColor.</summary>
    public static string Icon(Section section) => section switch {
        Section.Run => """<path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" d="M5 16V8a3 3 0 0 1 3-3h8a3 3 0 0 1 3 3v8zM5 12h14M8 20l1.5-4M16 20l-1.5-4"/>""",
        Section.Status => """<path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" d="M4 6h10M4 12h16M4 18h7"/><circle cx="19" cy="6" r="2" fill="currentColor"/>""",
        Section.Throttle => """<path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" d="M4.5 17a8.5 8.5 0 1 1 15 0M12 13l4-4"/><circle cx="12" cy="13" r="1.8" fill="currentColor"/>""",
        Section.Routes => """<path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" d="M5 20v-5a4 4 0 0 1 4-4h6a4 4 0 0 0 4-4V4"/><circle cx="5" cy="20" r="1.8" fill="currentColor"/><circle cx="19" cy="4" r="1.8" fill="currentColor"/>""",
        Section.Accessories => """<path fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" d="M12 21V12M12 12 6 4M12 12l6-8"/>""",
        Section.Panels => """<rect x="3.5" y="4.5" width="17" height="15" rx="2.5" fill="none" stroke="currentColor" stroke-width="2.2"/><path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" d="M7 15h4l3-5h3"/>""",
        Section.Roster => """<rect x="3" y="7" width="18" height="10" rx="3" fill="none" stroke="currentColor" stroke-width="2.2"/><circle cx="8" cy="19" r="1.6" fill="currentColor"/><circle cx="16" cy="19" r="1.6" fill="currentColor"/>""",
        Section.Connections => """<path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" d="M9 3v5M15 3v5M6 8h12v3a6 6 0 0 1-12 0zM12 17v4"/>""",
        Section.Layouts => """<path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linejoin="round" d="M12 3 3 8l9 5 9-5zM3 13l9 5 9-5"/>""",
        _ => """<circle cx="12" cy="12" r="3.2" fill="none" stroke="currentColor" stroke-width="2.2"/><path fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" d="M12 2.5v3M12 18.5v3M2.5 12h3M18.5 12h3M5.3 5.3l2.1 2.1M16.6 16.6l2.1 2.1M5.3 18.7l2.1-2.1M16.6 7.4l2.1-2.1"/>""",
    };

    /// <summary>The section's name in a CSS class (dcc-tile--…).</summary>
    public static string Css(Section section) => section.ToString().ToLowerInvariant();
}
