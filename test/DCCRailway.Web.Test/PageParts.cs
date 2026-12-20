using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace DCCRailway.Web.Test;

/// <summary>Finding a page's fields by their label and its buttons by their words, for any rendered page.</summary>
internal static class PageParts {
    public static IElement Field<T>(IRenderedComponent<T> cut, string label, IElement? scope = null) where T : IComponent {
        var l = (scope?.QuerySelectorAll("label") ?? cut.FindAll("label")).FirstOrDefault(e => e.TextContent.Trim() == label)
                ?? throw new AssertionException($"no label '{label}' in {cut.Markup}");
        return cut.Find($"[id='{l.GetAttribute("for")}']");
    }

    public static void Type<T>(IRenderedComponent<T> cut, string label, string value, IElement? scope = null) where T : IComponent {
        var input = Field(cut, label, scope);
        try {
            input.Input(value);
        } catch (MissingEventHandlerException) {
            input.Change(value);
        }
    }

    public static IElement Button<T>(IRenderedComponent<T> cut, string text) where T : IComponent =>
        cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text) ?? throw new AssertionException($"no button '{text}' in {cut.Markup}");

    public static IElement Named<T>(IRenderedComponent<T> cut, string name) where T : IComponent =>
        cut.FindAll("button").FirstOrDefault(b => b.GetAttribute("aria-label") == name) ?? throw new AssertionException($"no button named '{name}' in {cut.Markup}");
}
