namespace DCCRailway.Web.Components.Lists;

/// <summary>One tab or filter of a list page: its title, its count (none for no count), where it goes, and whether it is the one shown.</summary>
public sealed record ListTab(string Title, int? Count, string Href, bool On) {
    /// <summary>"Turnouts, 2", or just the title when there is no count.</summary>
    public string Text => Count is { } n ? $"{Title}, {n}" : Title;
}
