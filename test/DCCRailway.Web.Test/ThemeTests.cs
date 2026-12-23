using Microsoft.Extensions.DependencyInjection;
using System.Text.RegularExpressions;
using Bunit;
using Radzen;

namespace DCCRailway.Web.Test;

[TestFixture]
public class ThemeTests {
    [Test]
    public async Task Status_renders_inside_the_layout() {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose; // the search row's and strip's scripts
        ctx.Services.AddRadzenComponents();
        ctx.Services.AddSingleton(TimeProvider.System);
        ctx.Services.AddSingleton(new DCCRailway.Web.State.StyleChoice(new DCCRailway.Web.Test.Fakes.FakeDeviceStore()));
        await using var control = new Fakes.FakeControl();
        await using var session = await Fakes.Sessions.ReadyAsync(ctx, control);
        var cut = ctx.Render<DCCRailway.Web.Shell.MainLayout>(layout => layout.Add(l => l.Body, page => {
            page.OpenComponent<DCCRailway.Web.Pages.Status>(0);
            page.CloseComponent();
        }));
        Assert.That(cut.Find("main h1").TextContent, Is.EqualTo("Status"));
    }

    // Each palette colour, assigned to a custom property; the Radzen variables that matter resolve to it.
    [TestCase("--dcc-bg", "#F2F4F8")]
    [TestCase("--dcc-panel", "#FFFFFF")]
    [TestCase("--dcc-text", "#15202E")]
    [TestCase("--dcc-accent", "#2952E3")]
    [TestCase("--dcc-ground", "#F2F4F8")]
    [TestCase("--dcc-surface", "#FFFFFF")]
    [TestCase("--dcc-ink", "#15202E")]
    [TestCase("--dcc-thrown-tint", "#EAF0FF")]
    [TestCase("--dcc-thrown-border", "#2952E3")]
    [TestCase("--dcc-unknown-ink", "#526072")]
    [TestCase("--dcc-unknown-tint", "#F9FAFC")]
    [TestCase("--dcc-active-tint", "#EAF0FF")]
    [TestCase("--dcc-active-border", "#2952E3")]
    [TestCase("--dcc-occupied-tint", "#FCF0D6")]
    [TestCase("--dcc-occupied-border", "#F2B230")]
    [TestCase("--dcc-stop", "#D42F1E")]
    [TestCase("--rz-body-background-color", "#F2F4F8")]
    [TestCase("--rz-base-background-color", "#FFFFFF")]
    [TestCase("--rz-text-color", "#15202E")]
    [TestCase("--rz-primary", "#2952E3")]
    [TestCase("--rz-on-primary", "#FFFFFF")]
    [TestCase("--dcc-error", "#C2291F")]
    [TestCase("--rz-danger", "#C2291F")]
    public void Theme_sets_the_palette(string property, string colour) {
        Assert.That(Resolve(Declarations(), property), Is.EqualTo(colour).IgnoreCase);
    }

    // The sheet's defaults, before this device's pick is known, are Cobalt's tokens exactly.
    // Every colour drawn follows the style's tokens, light or dark. Outside :root the only colours written out are amber (occupied),
    // the power lamp's green, and white as text on the stop red.
    [Test]
    public void Only_the_kept_colours_are_written_as_literals() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var found = new List<string>();
        foreach (Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")) {
            var selector = rule.Groups[1].Value.Trim();
            if (selector == ":root") continue;
            foreach (Match colour in Regex.Matches(rule.Groups[2].Value, @"#[0-9A-Fa-f]{3,8}\b|rgba?\([^)]*\)")) {
                var c = colour.Value.ToUpperInvariant();
                var kept = c is "#F2B230" or "#2BB673" || (c == "#FFFFFF" && Regex.IsMatch(selector, "stop|emergency"));
                if (!kept) found.Add($"{selector}: {colour.Value}");
            }
        }
        Assert.That(found, Is.Empty);
    }

    [TestCase("--rz-base-background-color", "var(--dcc-panel)")]
    [TestCase("--rz-base-50", "var(--dcc-panel)")]
    [TestCase("--rz-base-lighter", "var(--dcc-panel)")]
    [TestCase("--rz-notification-container-background-color", "var(--dcc-panel)")]
    [TestCase("--rz-base", "var(--dcc-panel-2)")]
    [TestCase("--rz-base-100", "var(--dcc-panel-2)")]
    [TestCase("--rz-base-light", "var(--dcc-panel-2)")]
    [TestCase("--rz-base-200", "var(--dcc-line)")]
    [TestCase("--rz-base-300", "var(--dcc-line)")]
    [TestCase("--rz-base-400", "var(--dcc-muted)")]
    [TestCase("--rz-base-500", "var(--dcc-muted)")]
    [TestCase("--rz-base-600", "var(--dcc-muted)")]
    [TestCase("--rz-base-700", "var(--dcc-text)")]
    [TestCase("--rz-base-800", "var(--dcc-text)")]
    [TestCase("--rz-base-900", "var(--dcc-text)")]
    [TestCase("--rz-on-base", "var(--dcc-text)")]
    [TestCase("--rz-on-base-light", "var(--dcc-text)")]
    [TestCase("--rz-on-base-lighter", "var(--dcc-text)")]
    public void Radzens_greys_follow_the_tokens(string name, string value) =>
        Assert.That(Declarations().GetValueOrDefault(name), Is.EqualTo(value));

    // Before the app starts (the loading screen), a dark device already gets Cobalt's dark tokens, so there is no light flash.
    [Test]
    public void Before_the_style_is_known_a_dark_device_gets_cobalts_dark_tokens() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var block = Regex.Match(css, @"@media \(prefers-color-scheme: dark\)\s*\{\s*:root\s*\{([^}]*)\}\s*\}");
        Assert.That(block.Success, Is.True, "a dark :root block in fascia.css");
        var declared = Regex.Matches(block.Groups[1].Value, @"(--[\w-]+|color-scheme)\s*:\s*([^;]+);").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());
        Assert.Multiple(() => {
            foreach (var (name, value) in DCCRailway.Web.State.StyleTokens.Of(DCCRailway.Service.Config.Styles.Default, dark: true))
                Assert.That(declared.GetValueOrDefault(name), Is.EqualTo(value), name);
        });
    }

    // The panel editor shows each line in its own colour in every style, so painting one line over another always shows.
    [Test]
    public void The_panel_editor_shows_the_lines_own_colours() {
        var css = StripComments(File.ReadAllText(Path.Combine(Repo.WebRoot, "css", "dcc.css")));
        var rule = Regex.Match(css, @"\.dcc-editor-canvas\s*\{([^}]*)\}");
        Assert.That(rule.Success, Is.True);
        foreach (var slot in new[] { "main-1", "main-2", "other" })
            Assert.That(rule.Groups[1].Value, Does.Match($@"--dcc-plan-{slot}:\s*initial;"), slot);
    }

    [Test]
    public void Theme_defaults_are_cobalts_tokens() {
        var declared = Declarations();
        foreach (var (name, value) in DCCRailway.Web.State.StyleTokens.Of(DCCRailway.Service.Config.Styles.Default))
            Assert.That(declared.GetValueOrDefault(name), Is.EqualTo(value), name);
    }

    // Stop red is for Stop fills; text in red (errors, faults) uses the darker error red, readable on every built-in
    // background and on the error tint.
    [Test] // deferred minor of the styling step 3 review: "Works" was the accent, which on Signal orange reads like a warning
    public void Works_is_its_own_green_readable_in_light_and_dark() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        Assert.Multiple(() => {
            Assert.That(Regex.Match(css, @"\.dcc-test-works\s*\{([^}]*)\}").Groups[1].Value, Does.Contain("color: var(--dcc-good)"));
            foreach (var style in DCCRailway.Service.Config.Styles.BuiltIn) {
                foreach (var dark in new[] { false, true }) {
                    var t = DCCRailway.Web.State.StyleTokens.Of(style, dark).ToDictionary(kv => kv.Key, kv => kv.Value);
                    Assert.That(DCCRailway.Service.Config.StyleColours.Contrast(t["--dcc-good"], t["--dcc-bg"]), Is.GreaterThanOrEqualTo(4.5), $"{style.Id} dark={dark} on bg");
                    Assert.That(DCCRailway.Service.Config.StyleColours.Contrast(t["--dcc-good"], t["--dcc-panel"]), Is.GreaterThanOrEqualTo(4.5), $"{style.Id} dark={dark} on panel");
                }
            }
        });
    }

    [Test]
    public void Error_text_is_readable_on_every_built_in_background() {
        var declared = Declarations();
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var error = Resolve(declared, "--dcc-error");
        Assert.Multiple(() => {
            Assert.That(Regex.IsMatch(css, @"(?<![\w-])color:\s*var\(--dcc-stop\)"), Is.False, "red text uses --dcc-error, not --dcc-stop");
            foreach (var bg in DCCRailway.Service.Config.Styles.BuiltIn.Select(st => st.Background).Append(Resolve(declared, "--dcc-stop-tint")).Append("#FFFFFF"))
                Assert.That(DCCRailway.Service.Config.StyleColours.Contrast(error, bg), Is.GreaterThanOrEqualTo(4.5), bg);
        });
    }

    [Test]
    public void Reduced_motion_turns_off_animation() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var everything = Regex.Matches(css, @"@media\s*\(prefers-reduced-motion:\s*reduce\)\s*\{\s*\*, \*::before, \*::after\s*\{([^}]*)\}")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.That(everything, Has.Count.EqualTo(1), "one reduced-motion block for every element");
        Assert.Multiple(() => {
            Assert.That(everything[0], Does.Contain("animation: none !important"));
            Assert.That(everything[0], Does.Contain("transition: none !important"));
        });
    }

    [Test] // RF2: accent-coloured text uses the text shade, which is readable on every style
    public void Links_and_thrown_borders_use_the_accent_text_shade() {
        var declared = Declarations();
        Assert.Multiple(() => {
            Assert.That(declared["--rz-link-color"], Is.EqualTo("var(--dcc-accent-text)"));
            Assert.That(declared["--dcc-thrown-border"], Is.EqualTo("var(--dcc-accent-text)"));
        });
    }

    [Test] // RF1: amber means occupied, so nothing else may use it
    public void Amber_is_only_for_occupied() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        foreach (Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")) {
            var (selector, body) = (rule.Groups[1].Value.Trim(), rule.Groups[2].Value);
            if (selector.StartsWith(":root")) continue;
            if (body.Contains("--dcc-occupied") || body.Contains("#F2B230", StringComparison.OrdinalIgnoreCase))
                Assert.That(selector, Does.Contain("occupied").Or.Contain("dcc-panel"), $"{selector} uses amber");
        }
    }

    [Test] // deferred minor of the styling step 3 review: the accent border was 2.6 to 1 on Signal orange's soft fill
    public void A_pressed_area_chips_border_stands_out_on_its_fill() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        Assert.That(Regex.Match(css, @"(?m)^\.dcc-area-chip\[aria-pressed=""true""\]\s*\{([^}]*)\}").Groups[1].Value, Does.Contain("border-color: var(--dcc-accent-text)"));
        Assert.Multiple(() => {
            foreach (var style in DCCRailway.Service.Config.Styles.BuiltIn) {
                foreach (var dark in new[] { false, true }) {
                    var t = DCCRailway.Web.State.StyleTokens.Of(style, dark).ToDictionary(kv => kv.Key, kv => kv.Value);
                    Assert.That(DCCRailway.Service.Config.StyleColours.Contrast(t["--dcc-accent-text"], t["--dcc-soft"]), Is.GreaterThanOrEqualTo(3), $"{style.Id} dark={dark}");
                }
            }
        });
    }

    [Test]
    public void A_chip_not_known_is_dashed_and_a_set_route_has_a_dark_outline() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        string Rule(string s) => Regex.Match(css, Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            Assert.That(Rule(".dcc-chip--unknown"), Does.Contain("border-style: dashed"));
            Assert.That(Rule(".dcc-chip--set"), Does.Contain("border: 3px solid var(--dcc-text)"));
            Assert.That(Rule(".dcc-chip--faulted"), Does.Not.Contain("--dcc-stop"), "red fills are for stopping");
        });
    }

    [Test]
    public void The_pressed_area_and_the_switch_use_the_accent() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        string Rule(string s) => Regex.Match(css, "(?m)^" + Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            var area = Rule(".dcc-area-chip[aria-pressed=\"true\"]");
            Assert.That(area, Does.Contain("background-color: var(--dcc-soft)"));
            Assert.That(area, Does.Contain("border-color: var(--dcc-accent-text)"));
            Assert.That(area, Does.Contain("color: var(--dcc-text)"));
            Assert.That(Rule(".dcc-switch-input:checked::before"), Does.Contain("background-color: var(--dcc-accent)"));
            var plain = Rule(".dcc-button--plain, .dcc-button--quiet");
            Assert.That(plain, Does.Contain("background: var(--dcc-panel-2)"));
            Assert.That(plain, Does.Contain("border: 1px solid var(--dcc-line)"));
        });
    }

    [TestCase("--rz-on-info")]
    [TestCase("--rz-on-warning")]
    [TestCase("--rz-on-danger")]
    [TestCase("--rz-switch-circle-background-color")] // the Routes switch's off knob, on --rz-base-400 (the muted grey)
    public void Words_and_knobs_on_radzens_strong_fills_follow_dark_mode(string property) {
        // Deferred minor of the dark mode review: fixed white is unreadable on dark's light warning, info and danger colours.
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        Assert.That(Regex.Match(css, Regex.Escape(property) + @":\s*([^;]+);").Groups[1].Value.Trim(), Is.EqualTo("var(--dcc-panel)"));
    }

    [Test] // deferred minor of the dark mode review: the installed throttle's splash kept the old background (R7a: the one app's manifest)
    public void The_apps_manifest_uses_the_light_background() {
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Repo.IndexHtml)!, "manifest.webmanifest")))!;
        Assert.Multiple(() => {
            Assert.That((string?)manifest["background_color"], Is.EqualTo("#F2F4F8"));
            Assert.That((string?)manifest["theme_color"], Is.EqualTo("#F2F4F8"));
        });
    }

    [Test] // deferred minor of the 7B review: a long id pushed a row past a 390 px phone
    public void A_long_id_in_a_stock_or_train_row_wraps() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var rule = Regex.Match(css, @"(?m)^\.dcc-stock-row > \*[^{]*\{([^}]*)\}").Groups[1].Value;
        Assert.That(rule, Does.Contain("overflow-wrap: anywhere").And.Contain("min-width: 0"));
    }

    [Test] // RF2, RF5
    public void The_top_bar_is_light_and_the_current_page_is_filled() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        string Rule(string s) => Regex.Match(css, "(?m)^" + Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            Assert.That(Rule(".dcc-topbar"), Does.Contain("background-color: var(--dcc-panel)"));
            Assert.That(Rule(".dcc-topbar"), Does.Contain("border-bottom: 1px solid var(--dcc-line)"));
            Assert.That(Rule(".dcc-nav-link.active"), Does.Contain("background-color: var(--dcc-accent)"));
            Assert.That(Rule(".dcc-nav-link.active"), Does.Contain("color: var(--dcc-accent-ink)"));
            Assert.That(Rule(".dcc-nav-link.active"), Does.Not.Contain("underline"));
            Assert.That(css, Does.Not.Contain(".dcc-topbar :focus-visible"), "the page's own focus ring shows on a light bar");
        });
    }

    [Test] // a save with warnings must not look as calm as one without: not the not-known grey, not amber, not red
    public void Warnings_are_slate_not_grey_amber_or_red() {
        var declared = Declarations();
        Assert.Multiple(() => {
            Assert.That(declared["--rz-warning"], Is.EqualTo("var(--dcc-text)"));
            Assert.That(declared["--rz-on-warning"], Is.EqualTo("var(--dcc-panel)"));
            Assert.That(declared["--rz-warning-lighter"], Is.EqualTo("var(--dcc-soft)"));
            Assert.That(declared["--rz-on-warning-lighter"], Is.EqualTo("var(--dcc-text)"));
        });
    }

    [Test]
    public void Theme_sets_Barlow() {
        var declared = Declarations();
        Assert.That(Resolve(declared, "--rz-text-font-family"), Does.StartWith("\"Barlow\","));
        Assert.That(declared["--dcc-font-condensed"], Does.StartWith("\"Barlow Semi Condensed\","));
    }

    // A Radzen variable that was renamed or never existed would be overridden to no effect: every one we set must be one the
    // pinned Radzen version's Material base theme declares.
    [Test]
    public void Every_Radzen_variable_set_exists_in_the_Material_base_theme() {
        var material = File.ReadAllText(Repo.PackageFile("DCCRailway.Web", "Radzen.Blazor", Path.Combine("staticwebassets", "css", "material-base.css")));
        var known = Regex.Matches(material, @"(--rz-[\w-]+)\s*:").Select(m => m.Groups[1].Value).ToHashSet();
        var ours = Declarations().Keys.Where(k => k.StartsWith("--rz-", StringComparison.Ordinal)).ToList();
        Assert.That(ours, Is.Not.Empty);
        Assert.That(ours.Where(v => !known.Contains(v)), Is.Empty);
    }

    // Every url(...) in the theme points at a file that ships with it; fonts are real woff2.
    [Test]
    public void Every_url_in_the_theme_is_a_file_that_exists() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var urls = Regex.Matches(css, @"url\(\s*[""']?([^""')]+)[""']?\s*\)").Select(m => m.Groups[1].Value).ToList();
        Assert.That(urls, Is.Not.Empty);
        foreach (var url in urls) {
            Assert.That(url, Does.Not.Match("^[a-z]+:"), "relative, not another server");
            var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Repo.FasciaCss)!, url));
            Assert.That(File.Exists(file), Is.True, url);
            if (file.EndsWith(".woff2", StringComparison.Ordinal))
                Assert.That(File.ReadAllBytes(file).Take(4).ToArray(), Is.EqualTo("wOF2"u8.ToArray()), url);
        }
    }

    // The page asks nothing of any server but the one it came from (the layout room may have no internet).
    [Test]
    public void Index_names_no_other_server() {
        Assert.That(File.ReadAllText(Repo.IndexHtml), Does.Not.Match(@"(?i)(https?:)?//[a-z0-9.-]+\.[a-z]"));
    }

    /// <summary>Every custom property declared in fascia.css, name to value (comments removed).</summary>
    // The light declarations: the dark defaults (a prefers-color-scheme block) are read on their own, above; the mouse's smaller
    // control size (a media block over :root, as the dark one) is not a default either.
    private static Dictionary<string, string> Declarations() =>
        Regex.Matches(Regex.Replace(StripComments(File.ReadAllText(Repo.FasciaCss)), @"@media [^{]*\{\s*:root\s*\{[^}]*\}\s*\}", ""), @"(--[\w-]+|(?<![\w-])color-scheme)\s*:\s*([^;]+);")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());

    /// <summary>The value of <paramref name="property"/>, following <c>var(--x)</c> through the theme's own declarations.</summary>
    private static string Resolve(Dictionary<string, string> declared, string property) {
        var value = declared[property];
        for (var hops = 0; hops < 10 && Regex.Match(value, @"^var\((--[\w-]+)\)$") is { Success: true } m; hops++) value = declared[m.Groups[1].Value];
        return value;
    }

    [Test] // RF2, RF3
    public void A_primary_button_is_the_accent_with_its_ink_and_dims_when_disabled() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        string Rule(string s) => Regex.Match(css, "(?m)^" + Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            Assert.That(Rule(".dcc-button"), Does.Contain("background-color: var(--dcc-accent)"));
            Assert.That(Rule(".dcc-button"), Does.Contain("color: var(--dcc-accent-ink)"));
            Assert.That(Rule(".dcc-button"), Does.Contain("border-radius: var(--dcc-radius)"));
            Assert.That(Rule("a.dcc-button"), Does.Contain("text-decoration: none"));
            Assert.That(Rule(".dcc-button:disabled"), Does.Contain("opacity: 0.6"));
            Assert.That(Rule(".dcc-button--plain, .dcc-button--quiet"), Does.Contain("background: var(--dcc-panel-2)"));
            Assert.That(Rule(".dcc-button--danger"), Does.Contain("color: var(--dcc-error)"));
            Assert.That(Rule(".dcc-button--danger"), Does.Not.Contain("--dcc-stop"));
        });
    }

    [Test] // RF1: a red fill means stop
    public void Only_stop_buttons_fill_with_red() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        string[] stops = ["dcc-stop-all", "dcc-throttle-stop", "dcc-loco-stop", "dcc-emergency-stop", "dcc-style-preview-stop"];
        foreach (Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")) {
            var (selector, body) = (rule.Groups[1].Value.Trim(), rule.Groups[2].Value);
            if (selector.StartsWith(":root")) continue;
            if (Regex.IsMatch(body, @"background(-color)?:\s*var\(--dcc-stop\)"))
                Assert.That(stops.Any(selector.Contains), Is.True, $"{selector} fills with red");
        }
    }

    [Test]
    public void Fields_links_and_checkboxes_use_the_tokens() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var root = Declarations();
        string Rule(string s) => Regex.Match(css, "(?m)^" + Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            Assert.That(root.GetValueOrDefault("--rz-input-border"), Is.EqualTo("1px solid var(--dcc-line)"));
            Assert.That(root.GetValueOrDefault("--rz-input-border-radius"), Is.EqualTo("var(--dcc-radius)"));
            Assert.That(root.GetValueOrDefault("--rz-input-focus-border"), Is.EqualTo("1px solid var(--dcc-accent)"));
            Assert.That(root.GetValueOrDefault("--rz-checkbox-checked-background-color"), Is.EqualTo("var(--dcc-accent)"));
            Assert.That(Rule("a"), Does.Contain("color: var(--dcc-accent-text)"));
            Assert.That(Rule("input[type=\"checkbox\"], input[type=\"radio\"]"), Does.Contain("accent-color: var(--dcc-accent)"));
            foreach (var field in new[] { ".dcc-input", ".dcc-select-label select" }) {
                Assert.That(Rule(field), Does.Contain("border: 1px solid var(--dcc-line)"), field);
                Assert.That(Rule(field), Does.Contain("border-radius: var(--dcc-radius)"), field);
            }
        });
    }

    [Test]
    public void Every_tab_is_selected_the_same_way_with_no_underline() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var selected = Regex.Match(css, @"(?m)^([^{}]*\.dcc-panel-tab\[aria-pressed=""true""\][^{}]*)\{([^}]*)\}");
        Assert.Multiple(() => {
            Assert.That(selected.Groups[1].Value, Does.Contain(".dcc-roster-tab[aria-current=\"page\"]"));
            Assert.That(selected.Groups[1].Value, Does.Contain(".rz-tabview-nav li.rz-tabview-selected"));
            Assert.That(selected.Groups[2].Value, Does.Contain("border: 2px solid var(--dcc-accent)"));
            Assert.That(Regex.Match(css, @"(?m)^\.dcc-roster-tabs\s*\{([^}]*)\}").Groups[1].Value, Does.Not.Contain("border-bottom"));
            Assert.That(Regex.Match(css, @"(?m)^\.dcc-roster-tab\s*\{([^}]*)\}").Groups[1].Value, Does.Not.Contain("border-bottom"));
        });
    }

    [Test]
    public void A_list_row_lays_out_whatever_it_holds_and_never_stretches_its_button() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var row = Regex.Match(css, @"(?m)^\.dcc-look-row\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            Assert.That(row, Does.Contain("display: flex"));
            Assert.That(row, Does.Contain("border: 1px solid var(--dcc-line)"));
            Assert.That(css, Does.Contain(".dcc-look-row > .dcc-look-name { flex: 1 1 auto; }"));
            Assert.That(css, Does.Contain(".dcc-look-row > .dcc-button { flex: none; }"));
        });
    }

    [Test] // RF5
    public void No_colour_from_the_old_palette_is_left() {
        string[] old = ["#1B57A0", "#D6E6FA", "#17262B", "#8A4B00", "#FFF4D6", "#2E6B2A", "#DCEFD5", "#F7F8F4", "#9E2A5B", "#F7DCE5",
                        "rgba(23,38,43", "#D5DBD0"];
        static string Squeeze(string s) => Regex.Replace(s, @"\s+", "");
        var root = Path.Combine(Repo.Root, "src", "DCCRailway.Web");
        var sep = Path.DirectorySeparatorChar;
        var hits = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".css") || f.EndsWith(".razor") || f.EndsWith(".cs"))
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
            .SelectMany(f => old.Where(c => Squeeze(File.ReadAllText(f)).Contains(c, StringComparison.OrdinalIgnoreCase)).Select(c => $"{Path.GetFileName(f)}: {c}"))
            .ToList();
        Assert.That(hits, Is.Empty);
    }

    [Test]
    public void Forms_are_cards_and_headings_match_run_trains() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        Assert.Multiple(() => {
            Assert.That(css, Does.Contain(".dcc-run-plan, .dcc-run-moving, .dcc-run-throttle > .dcc-throttle, .dcc-card, .dcc-form {"));
            Assert.That(Regex.IsMatch(css, @"(?m)^h1, \.dcc-run-title \{"), Is.True);
            var dcc = StripComments(File.ReadAllText(Path.Combine(Repo.WebRoot, "css", "dcc.css")));
            Assert.That(Regex.Match(dcc, @"(?m)^[^{}]*\.dcc-editor-tool\[aria-pressed=""true""\][^{]*\{([^}]*)\}").Groups[1].Value,
                Does.Contain("var(--dcc-accent)"));
        });
    }

    [Test]
    public void Field_labels_and_tab_hovers_use_the_tokens() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        var root = Declarations();
        Assert.Multiple(() => {
            Assert.That(root.GetValueOrDefault("--rz-input-placeholder-color"), Is.EqualTo("var(--dcc-muted)"));
            Assert.That(root.GetValueOrDefault("--rz-form-field-label-focus-color"), Is.EqualTo("var(--dcc-accent-text)"));
            Assert.That(root.GetValueOrDefault("--rz-tabs-tab-selected-top-border-color"), Is.EqualTo("var(--dcc-line)"));
            Assert.That(root.GetValueOrDefault("--dcc-rule"), Is.EqualTo("var(--dcc-line)"));
            Assert.That(root.GetValueOrDefault("--rz-text-secondary-color"), Is.EqualTo("var(--dcc-muted)"));
            Assert.That(root.GetValueOrDefault("--rz-text-tertiary-color"), Is.EqualTo("var(--dcc-muted)"));
            Assert.That(Regex.Match(css, @"(?m)^\.dcc-file-choice:has\(\.dcc-file-input:disabled\) \.dcc-button\s*\{([^}]*)\}").Groups[1].Value,
                Does.Contain("opacity: 0.6"));
        });
    }

    [Test] // seen in the run-trains baselines: the throttle card still had square, black-bordered fields and loco tiles
    public void The_throttle_cards_fields_and_loco_tiles_are_in_the_style() {
        var css = StripComments(File.ReadAllText(Repo.FasciaCss));
        string Rule(string s) => Regex.Match(css, "(?m)^" + Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Multiple(() => {
            foreach (var rule in new[] { ".dcc-throttle-field select, .dcc-throttle-field input", ".dcc-pick-loco" }) {
                Assert.That(Rule(rule), Does.Contain("border: 1px solid var(--dcc-line)"), rule);
                Assert.That(Rule(rule), Does.Contain("border-radius: var(--dcc-radius)"), rule);
            }
            Assert.That(Rule(".dcc-pick-loco"), Does.Contain("background-color: var(--dcc-panel-2)"));
            Assert.That(Rule(".dcc-pick-loco"), Does.Contain("font: inherit"), "Barlow, not the browser's button font");
        });
    }

    private static string StripComments(string css) => Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);

    // ---- the 2026-12-23 refresh: the shared parts' stylesheet, after fascia.css so its rules win while both are loaded

    [Test]
    public void Every_shell_links_dcc_css_after_fascia_css() {
        foreach (var index in new[] { Repo.IndexHtml }) { // R7a: the one app (the throttle app is gone)
            var html = File.ReadAllText(index);
            var fascia = html.IndexOf("_content/DCCRailway.Web/css/fascia.css", StringComparison.Ordinal);
            var dcc = html.IndexOf("_content/DCCRailway.Web/css/dcc.css", StringComparison.Ordinal);
            Assert.That(dcc, Is.GreaterThan(fascia).And.GreaterThan(-1), index);
        }
    }

    [Test]
    public void The_shared_parts_take_their_colours_from_the_style() {
        var css = StripComments(File.ReadAllText(Path.Combine(Repo.Root, "src", "DCCRailway.Web", "wwwroot", "css", "dcc.css")));
        Assert.Multiple(() => {
            foreach (var part in new[] { ".dcc-b", ".dcc-b--primary", ".dcc-b--good", ".dcc-b--stop", ".dcc-b--danger", ".dcc-b--on", ".dcc-b--sm",
                         ".dcc-tile", ".dcc-lampdot--on", ".dcc-lampdot--off", ".dcc-lampdot--unknown", ".dcc-lamp", ".dcc-pill", ".dcc-list",
                         ".dcc-box", ".dcc-item", ".dcc-facts", ".dcc-formfield", ".dcc-textbox", ".dcc-seg", ".dcc-toggle", ".dcc-strip",
                         ".dcc-group", ".dcc-ptitle" })
                Assert.That(css, Does.Match(Regex.Escape(part) + @"[\s,{.:\[]"), part);
            Assert.That(Regex.Match(css, @"\.dcc-lampdot--on\s*\{([^}]*)\}").Groups[1].Value, Does.Contain("var(--dcc-lamp-on)"));
            Assert.That(Regex.Match(css, @"\.dcc-b--primary\s*\{([^}]*)\}").Groups[1].Value, Does.Contain("var(--dcc-accent-edge)"));
            Assert.That(Regex.Match(css, @"\.dcc-b--stop\s*\{([^}]*)\}").Groups[1].Value, Does.Contain("var(--dcc-lamp-off)"));
            Assert.That(css, Does.Not.Match(@"#2952E3|#1B3BB0"), "no Cobalt colour written in: the style sets them");
        });
    }

    [Test] // the 2026-12-23 logo: the turnout on green, as the favicon, the phone home-screen icon and the installed app's icons
    public void The_app_icon_is_the_logo() {
        var root = Path.Combine(Repo.Root, "src", "DCCRailway.Web.Wasm", "wwwroot");
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(root, "manifest.webmanifest")))!;
        var icons = manifest["icons"]!.AsArray().Select(i => ((string?)i!["src"], (string?)i!["sizes"])).ToList();
        var html = File.ReadAllText(Repo.IndexHtml);
        Assert.Multiple(() => {
            Assert.That(File.ReadAllText(Path.Combine(root, "favicon.svg")), Does.Contain("#1BB673").And.Contain("#0B7A8A"));
            Assert.That(icons, Does.Contain(("icon-192.png", "192x192")).And.Contain(("icon-512.png", "512x512")));
            foreach (var png in new[] { "icon-192.png", "icon-512.png", "apple-touch-icon.png" })
                Assert.That(File.Exists(Path.Combine(root, png)), Is.True, png);
            Assert.That(html, Does.Contain("<link rel=\"apple-touch-icon\" href=\"apple-touch-icon.png\"/>"));
            Assert.That(html, Does.Contain("<link rel=\"manifest\" href=\"manifest.webmanifest\"/>"));
        });
    }

    [Test] // final review of R1: the shared parts must follow dark mode, so no fixed light fill or edge in dcc.css
    public void The_shared_parts_use_no_fixed_light_fills() {
        var css = File.ReadAllText(Path.Combine(Repo.Root, "src", "DCCRailway.Web", "wwwroot", "css", "dcc.css"));
        foreach (var fixedColour in new[] { "#F3F5F8", "#B9C2CF", "#263243", "#C9D0DA", "#D5DBE3", "#E6F5EC", "#FDECEA", "#146B39", "#A9DDBF", "#F3B8B0" })
            Assert.That(css, Does.Not.Contain(fixedColour).IgnoreCase, fixedColour);
        // the toggle's knob is white on its track in both modes; any other white fill would glare in dark
        var withoutKnob = string.Join('\n', css.Split('\n').Where(l => !l.StartsWith(".dcc-toggle i::after", StringComparison.Ordinal)));
        Assert.That(withoutKnob, Does.Not.Match(@"background:\s*#FFFFFF"), "a white fill");
    }

    [Test] // final review of R1: the old search box (SearchBox) and the new search row shared .dcc-search
    public void The_search_row_has_its_own_class() {
        var css = File.ReadAllText(Path.Combine(Repo.Root, "src", "DCCRailway.Web", "wwwroot", "css", "dcc.css"));
        Assert.That(css, Does.Not.Contain(".dcc-search"));
    }
}
