using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>Saves one of the layout's own styles changed in place (its route look, dark mode or words), as one config edit.</summary>
public static class StyleSave {
    /// <summary>Sends <paramref name="style"/> as the new version of the style with its id. The errors when it was refused; none when saved.</summary>
    public static async Task<IReadOnlyList<string>> SaveAsync(RailwaySession session, StyleConfig style, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(style);
        if (Styles.BuiltIn.Any(b => b.Id == style.Id)) return ["Built-in styles are fixed: make a copy to change one."];
        EditResult? result = null;
        try {
            await session.RunAsync(async c => result = await c.EditAsync(Edits.Save(ConfigKind.Styles, style.Id, style.Id, style, exists: true), ct));
        } catch (Exception ex) {
            return [ex.Message];
        }
        if (result is null) return [RailwaySession.RefusedText];
        return result.Applied ? [] : result.Errors;
    }
}
