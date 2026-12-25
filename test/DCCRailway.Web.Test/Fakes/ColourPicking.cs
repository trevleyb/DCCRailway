using AngleSharp.Dom;
using Bunit;
using static DCCRailway.Web.Test.Fakes.EventuallyExtensions;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>Reading and setting a colour picker (Editing/ColourPicker) on a page under test.</summary>
public static class ColourPicking {
    private static IElement Find(IEnumerable<IElement> fields, string label) =>
        fields.FirstOrDefault(f => f.QuerySelector(".dcc-colour-label")?.TextContent.Trim() == label) ?? throw new AssertionException($"no colour '{label}'");

    /// <summary>The colour shown, as #RRGGBB; null for none.</summary>
    public static string? Shown(IEnumerable<IElement> fields, string label) {
        var style = Find(fields, label).QuerySelector(".dcc-colour-chip")?.GetAttribute("style");
        return style is null ? null : style.Replace("background:", "").Trim();
    }

    /// <summary>Opens the picker and types the code; null presses None.</summary>
    public static void Pick(Func<IEnumerable<IElement>> fields, string label, string? colour) {
        Act(() => Find(fields(), label).QuerySelector("button.dcc-colour-button")!.Click());
        if (colour is null) Act(() => Find(fields(), label).QuerySelectorAll(".dcc-colour-pop button").First(b => b.TextContent.Trim() == "None").Click());
        else Act(() => Find(fields(), label).QuerySelector("input.dcc-colour-code")!.Change(colour));
    }
}
