using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DCCRailway.Web.E2E;

/// <summary>Filling the app's forms in a real browser, and reading the layout back through the API.</summary>
internal static class Forms {
    /// <summary>Goes to a page of the app without loading the app again (as a link inside it does).</summary>
    public static async Task GoAsync(IPage page, string path) {
        await page.EvaluateAsync("p => Blazor.navigateTo(p)", path);
        await Expect(page).ToHaveURLAsync(Address(path.Split('?')[0]));
    }

    /// <summary>A page's whole address: any host, exactly this path, any query.</summary>
    public static Regex Address(string path) => new("^https?://[^/]+" + Regex.Escape(path) + @"(\?.*)?$");

    /// <summary>Types into the text box labelled <paramref name="label"/>.</summary>
    public static Task TextAsync(ILocator scope, string label, string value) => scope.GetByLabel(label, new() { Exact = true }).FillAsync(value);

    /// <summary>Types a number and leaves the box, which is when a number box sends its value.</summary>
    public static async Task NumberAsync(ILocator scope, string label, int value) {
        var box = scope.GetByLabel(label, new() { Exact = true });
        await box.FillAsync(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await box.PressAsync("Tab");
    }

    /// <summary>Opens the drop-down labelled <paramref name="label"/> and picks the option whose words match.</summary>
    public static async Task ChooseAsync(ILocator scope, string label, Regex option) {
        var box = scope.GetByRole(AriaRole.Combobox, new() { Name = label, Exact = true });
        await box.ClickAsync();
        var list = await box.GetAttributeAsync("aria-controls") ?? throw new InvalidOperationException($"drop-down {label} names no list");
        var page = box.Page;
        await page.Locator($"[id=\"{list}\"]").Locator("li").Filter(new() { HasTextRegex = option }).First.ClickAsync();
        await Expect(page.Locator($"[id=\"{list}\"]")).Not.ToBeVisibleAsync();
    }

    public static Task ChooseAsync(ILocator scope, string label, string option) =>
        ChooseAsync(scope, label, new Regex("^\\s*" + Regex.Escape(option) + "\\s*$"));

    /// <summary>An option that is an item: its id, then its name if it has one.</summary>
    public static Regex Item(string id) => new("^\\s*" + Regex.Escape(id) + "(, .*)?\\s*$");

    /// <summary>Presses Save and waits until the page has gone back to <paramref name="listPath"/>.</summary>
    public static async Task SaveAsync(IPage page, string listPath) {
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(Address(listPath));
    }

    public static async Task<JsonElement> GetAsync(ServerProcess server, string path) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var reply = await http.GetAsync(server.Url + path);
        var text = await reply.Content.ReadAsStringAsync();
        Assert.That(reply.IsSuccessStatusCode, Is.True, $"GET {path} answered {(int)reply.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<int> StatusOfAsync(ServerProcess server, string path) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var reply = await http.GetAsync(server.Url + path);
        return (int)reply.StatusCode;
    }

    public static async Task PostAsync(ServerProcess server, string path, string json) {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var reply = await http.PostAsync(server.Url + path, new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.That(reply.IsSuccessStatusCode, Is.True, $"POST {path} answered {(int)reply.StatusCode}: {await reply.Content.ReadAsStringAsync()}");
    }

    /// <summary>JSON with every object's keys sorted, so two maps that differ only in order read the same.</summary>
    public static string Sorted(JsonNode? node) {
        static JsonNode? Sort(JsonNode? n) => n switch {
            JsonObject o => new JsonObject(o.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => KeyValuePair.Create(kv.Key, Sort(kv.Value)))),
            JsonArray a  => new JsonArray(a.Select(Sort).ToArray()),
            null         => null,
            _            => JsonNode.Parse(n.ToJsonString())
        };
        return Sort(node)?.ToJsonString() ?? "null";
    }

    /// <summary>
    /// Fails unless every element of <paramref name="tagNames"/> that is shown is at least 44 px tall (a check box or radio is
    /// measured by the row it sits in) and the document does not scroll sideways at <paramref name="width"/>.
    /// </summary>
    public static async Task AssertFitsAPhoneAsync(IPage page, int width, string what) {
        var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        var wide = await page.EvaluateAsync<string[]>($$"""
            () => [...document.body.querySelectorAll("*")]
                .filter(e => e.getBoundingClientRect().right > {{width}} + 0.5 && e.getBoundingClientRect().width > 0)
                .filter(e => ![...e.children].some(c => c.getBoundingClientRect().right > {{width}} + 0.5))
                .slice(0, 8)
                .map(e => `${e.tagName.toLowerCase()}.${String(e.className).trim().split(/\s+/).join(".")}: right ${Math.round(e.getBoundingClientRect().right)} px`)
            """);
        var small = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll("button, input, select, textarea, [role=combobox], [role=tab], a.dcc-button, .dcc-chip")]
                .filter(e => e.type !== "hidden" && e.getAttribute("aria-hidden") !== "true" && e.closest("[aria-hidden=true]") === null)
                .map(e => {
                    const target = (e.type === "checkbox" || e.type === "radio") ? (e.closest(".dcc-choice, .dcc-field--check, .dcc-seg label") ?? e) : e;
                    const r = target.getBoundingClientRect();
                    return { e, r };
                })
                .filter(x => x.r.width > 0 && x.r.height > 0 && getComputedStyle(x.e).visibility !== "hidden")
                .filter(x => x.r.height < 44)
                .map(x => `${x.e.tagName.toLowerCase()}${x.e.className ? "." + String(x.e.className).trim().split(/\s+/).join(".") : ""} "${(x.e.getAttribute("aria-label") ?? x.e.textContent ?? x.e.name ?? "").trim().slice(0, 40)}": ${Math.round(x.r.height)} px`)
            """);
        Assert.Multiple(() => {
            Assert.That(scrollWidth, Is.EqualTo(width), $"{what}: the page is wider than the phone's screen ({string.Join("; ", wide)})");
            Assert.That(small, Is.Empty, $"{what}: controls under 44 px tall");
        });
    }
}
