using System.Reflection;
using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Config;

/// <summary>An edit that can't be applied: a malformed item, a duplicate id, or a missing id or book.</summary>
public sealed class ConfigEditException(string message, EditFailure failure = EditFailure.Rejected) : Exception(message) {
    /// <summary>Why the edit can't be applied (<see cref="EditFailure.Malformed"/>, <see cref="EditFailure.NotFound"/> or <see cref="EditFailure.Rejected"/>).</summary>
    public EditFailure Failure { get; } = failure;
}

/// <summary>One edit to a config. A batch of them is applied, in order, by <see cref="ConfigEdits.Apply"/>.</summary>
public abstract record ConfigEdit {
    private ConfigEdit() { }

    /// <summary>Adds <paramref name="Item"/> (the JSON of one list entry) to the list of <paramref name="Kind"/>.</summary>
    public sealed record Add(ConfigKind Kind, JsonElement Item) : ConfigEdit;

    /// <summary>Replaces the entry <paramref name="Id"/> with <paramref name="Item"/>, which must keep the id (use <see cref="Rename"/>).</summary>
    public sealed record Update(ConfigKind Kind, string Id, JsonElement Item) : ConfigEdit;

    /// <summary>Removes the entry <paramref name="Id"/>. References to it are left for the checker to report.</summary>
    public sealed record Remove(ConfigKind Kind, string Id) : ConfigEdit;

    /// <summary>Renames the entry and rewrites every reference to it (<see cref="ReferenceMap"/>).</summary>
    public sealed record Rename(ConfigKind Kind, string OldId, string NewId) : ConfigEdit;

    /// <summary>
    /// Sets the rule book <paramref name="Name"/> to <paramref name="Text"/>, which must declare <c>book "Name"</c>; null removes it.
    /// A new book is the file <c>rules/Name.rules</c>. The text is kept in <see cref="RailwayConfig.RuleBookTexts"/>.
    /// </summary>
    public sealed record SetRuleBook(string Name, string? Text) : ConfigEdit;

    /// <summary>
    /// Replaces the settings of <c>railway.json</c> (<c>name</c>, <c>defaultThrottleConnection</c>, <c>routeStepMs</c>) with
    /// <paramref name="Item"/>; a field left out takes its default, as if the file were edited by hand.
    /// </summary>
    public sealed record SetSettings(JsonElement Item) : ConfigEdit;
}

/// <summary>A rename made by a batch, for the reconciler to move running state from the old id to the new one.</summary>
public sealed record RenameRecord(ConfigKind Kind, string OldId, string NewId);

/// <summary>
/// The result of <see cref="ConfigEdits.Apply"/>. <paramref name="ChangedKinds"/> are the lists that differ (the files to
/// write); <paramref name="ChangedBooks"/> are the rule books added, changed or removed; <paramref name="SettingsChanged"/>
/// is true when a <c>railway.json</c> field changed (for example a connection rename rewrote <c>DefaultThrottleConnection</c>).
/// </summary>
public sealed record EditOutcome(RailwayConfig Next, IReadOnlyList<RenameRecord> Renames, IReadOnlySet<ConfigKind> ChangedKinds,
    IReadOnlySet<string> ChangedBooks, bool SettingsChanged) {
    /// <summary>
    /// The file (relative to the config folder, as in <see cref="RailwayConfig.RuleBooks"/>) of each of <see cref="ChangedBooks"/>.
    /// A path in <c>Next.RuleBooks</c> is written with <c>Next.RuleBookTexts[path]</c>; a path that is not is deleted.
    /// </summary>
    public IReadOnlyDictionary<string, string> BookFiles { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Which item of <see cref="Next"/> is which item of the config before the batch. Internal to the service: state carries by it.</summary>
    public IdentityMap Identity { get; init; } = null!;
}

public static class ConfigEdits {
    /// <summary>The loader's options, but an explicit null for a field that can't be null is an error.</summary>
    private static readonly JsonSerializerOptions ItemOptions = new(ConfigLoader.Options) { RespectNullableAnnotations = true };

    /// <summary>The kinds whose ids are one namespace (a mast's rule slot names a block, turnout or signal by id alone; a route is one too).</summary>
    private static readonly ConfigKind[] EntityKinds =
        [ConfigKind.Locos, ConfigKind.Turnouts, ConfigKind.Lights, ConfigKind.Sensors, ConfigKind.Blocks, ConfigKind.Signals, ConfigKind.Routes];

    /// <summary>
    /// Applies <paramref name="batch"/> to <paramref name="current"/>, in order, each edit seeing the ones before it. Pure: no
    /// file is read or written, and <paramref name="current"/> is not changed. All or nothing: if any edit fails, it throws.
    /// The result is not checked; that is the caller's job (<see cref="ConfigValidator.Check"/>).
    /// </summary>
    /// <exception cref="ConfigEditException">an edit is malformed, adds or renames to an id in use, or names a missing id or book.</exception>
    public static EditOutcome Apply(RailwayConfig current, IReadOnlyList<ConfigEdit> batch) {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(batch);

        var c = current;
        var renames = new List<RenameRecord>();
        var books = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // One slot per item of c, in list order: the id the item had in current (null once added by the batch).
        var origin = Enum.GetValues<ConfigKind>().ToDictionary(k => k, k => Items(current, k).Select(i => (string?)IdOf(i)).ToList());
        foreach (var edit in batch) {
            switch (edit) {
                case ConfigEdit.Add a:
                    c = AddItem(c, a.Kind, Parse(a.Kind, a.Item));
                    origin[a.Kind].Add(null);
                    continue;
                case ConfigEdit.Remove r:
                    var index = IndexOf(c, r.Kind, r.Id);
                    c = RemoveItem(c, r.Kind, r.Id);
                    origin[r.Kind].RemoveAt(index);
                    continue;
            }
            // Update and rename keep an item's place in its list, so its slot stays.
            c = edit switch {
                ConfigEdit.Update u      => UpdateItem(c, u),
                ConfigEdit.Rename r      => RenameItem(c, r, renames),
                ConfigEdit.SetRuleBook b => SetBook(c, b, books),
                ConfigEdit.SetSettings s => SetSettings(c, s),
                null                     => throw new ConfigEditException("an edit in the batch is null"),
                _                        => throw new ConfigEditException($"unknown edit {edit.GetType().Name}")
            };
        }

        var changedKinds = Enum.GetValues<ConfigKind>().Where(k => !ReferenceEquals(Items(current, k), Items(c, k))).ToHashSet();
        var settingsChanged = current.Name != c.Name || current.DefaultThrottleConnection != c.DefaultThrottleConnection
                              || current.RouteStepMs != c.RouteStepMs;
        return new EditOutcome(c, renames, changedKinds, books.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), settingsChanged) {
            BookFiles = books,
            Identity = new IdentityMap(origin.ToDictionary(e => e.Key,
                e => Items(c, e.Key).Select((item, i) => (e.Value[i], IdOf(item))).ToList()))
        };
    }

    private static RailwayConfig AddItem(RailwayConfig c, ConfigKind kind, object item) {
        var id = IdOf(item);
        EnsureFree(c, kind, id, except: null);
        return With(c, kind, [.. Items(c, kind), item]);
    }

    private static RailwayConfig UpdateItem(RailwayConfig c, ConfigEdit.Update u) {
        var index = IndexOf(c, u.Kind, u.Id);
        var item = Parse(u.Kind, u.Item);
        var id = IdOf(item);
        if (id != IdOf(Items(c, u.Kind)[index])) {
            throw new ConfigEditException($"{Noun(u.Kind)} '{u.Id}': the item's id is '{id}'; use rename to change an id");
        }
        return With(c, u.Kind, Replace(Items(c, u.Kind), index, item));
    }

    private static RailwayConfig RemoveItem(RailwayConfig c, ConfigKind kind, string id) {
        var index = IndexOf(c, kind, id);
        return With(c, kind, Items(c, kind).Where((_, i) => i != index).ToList());
    }

    private static RailwayConfig RenameItem(RailwayConfig c, ConfigEdit.Rename r, List<RenameRecord> renames) {
        var index = IndexOf(c, r.Kind, r.OldId);
        var item = Items(c, r.Kind)[index];
        var oldId = IdOf(item);
        if (string.IsNullOrWhiteSpace(r.NewId)) throw new ConfigEditException($"{Noun(r.Kind)} '{oldId}': the new id is empty");
        if (oldId == r.NewId) return c;
        EnsureFree(c, r.Kind, r.NewId, except: oldId);

        var record = new RenameRecord(r.Kind, oldId, r.NewId);
        renames.Add(record);
        var renamed = With(c, r.Kind, Replace(Items(c, r.Kind), index, WithId(item, r.NewId)));
        return ReferenceMap.RewriteAll(renamed, record);
    }

    /// <summary>The fields of <c>railway.json</c> an edit sets.</summary>
    private sealed record SettingsItem(string? Name = null, string? DefaultThrottleConnection = null, int? RouteStepMs = null);

    private static RailwayConfig SetSettings(RailwayConfig c, ConfigEdit.SetSettings s) {
        SettingsItem? item;
        try {
            item = s.Item.Deserialize<SettingsItem>(ItemOptions);
        } catch (JsonException ex) {
            throw new ConfigEditException($"malformed settings: {ex.Message}", EditFailure.Malformed);
        }
        if (item is null) throw new ConfigEditException("malformed settings: null", EditFailure.Malformed);
        return c with { Name = item.Name, DefaultThrottleConnection = item.DefaultThrottleConnection, RouteStepMs = item.RouteStepMs ?? RailwayConfig.DefaultRouteStepMs };
    }

    private static RailwayConfig SetBook(RailwayConfig c, ConfigEdit.SetRuleBook b, Dictionary<string, string> changed) {
        var name = b.Name;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.IndexOfAny(['/', '\\']) >= 0) {
            throw new ConfigEditException($"rule book name '{name}' can't be a file name");
        }

        var files = new Dictionary<string, string>(c.RuleBookFiles, StringComparer.OrdinalIgnoreCase);
        var texts = new Dictionary<string, string>(c.RuleBookTexts, StringComparer.Ordinal);
        var paths = c.RuleBooks.ToList();
        var exists = files.TryGetValue(name, out var path);

        if (b.Text is null) {
            if (!exists) throw new ConfigEditException($"no rule book '{name}'", EditFailure.NotFound);
            files.Remove(name);
            texts.Remove(path!);
            paths.RemoveAll(p => p == path);
        } else {
            var declared = RuleLibrary.DeclaredName(b.Text);
            if (declared != name) {
                throw new ConfigEditException(declared is null
                    ? $"rule book '{name}': the text has no book \"{name}\" line"
                    : $"rule book '{name}': the text declares book \"{declared}\"");
            }
            if (!exists) {
                path = $"{ConfigKinds.RulesFolder}/{name}.rules";
                if (paths.Contains(path, StringComparer.OrdinalIgnoreCase)) {
                    throw new ConfigEditException($"rule book '{name}': {path} already holds another book");
                }
                paths.Add(path);
            }
            files.Remove(name); // a case-only change of the declared name
            files[name] = path!;
            texts[path!] = b.Text;
        }

        changed[name] = path!;
        return c with { RuleBooks = paths, RuleBookFiles = files, RuleBookTexts = texts };
    }

    /// <summary>Deserialises one list entry with the loader's options.</summary>
    private static object Parse(ConfigKind kind, JsonElement json) {
        object? item;
        try {
            item = json.Deserialize(ItemType(kind), ItemOptions);
        } catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) {
            throw new ConfigEditException($"malformed {Noun(kind)}: {ex.Message}", EditFailure.Malformed);
        }
        if (item is null) throw new ConfigEditException($"malformed {Noun(kind)}: null", EditFailure.Malformed);
        if (string.IsNullOrWhiteSpace(IdOf(item))) throw new ConfigEditException($"malformed {Noun(kind)}: no id", EditFailure.Malformed);

        // A field left out of the JSON is null even where it can't be: refuse rather than hand the checker a null.
        var nullability = new NullabilityInfoContext();
        foreach (var p in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
            if (p.PropertyType.IsValueType || p.GetIndexParameters().Length > 0) continue;
            if (nullability.Create(p).ReadState == NullabilityState.NotNull && p.GetValue(item) is null) {
                throw new ConfigEditException($"malformed {Noun(kind)} '{IdOf(item)}': no {JsonNamingPolicy.CamelCase.ConvertName(p.Name)}", EditFailure.Malformed);
            }
        }
        FindNestedNull(item, "", out var path);
        if (path is not null) throw new ConfigEditException($"malformed {Noun(kind)} '{IdOf(item)}': {path} is null", EditFailure.Malformed);
        return item;
    }

    /// <summary>
    /// Sets <paramref name="path"/> to the field path (such as <c>sensors[0]</c>) of the first null inside a list or map of
    /// <paramref name="value"/>, looking through nested items; it is left null when there is none.
    /// </summary>
    private static void FindNestedNull(object value, string prefix, out string? path) {
        path = null;
        foreach (var p in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
            if (p.PropertyType.IsValueType || p.GetIndexParameters().Length > 0 || p.GetValue(value) is not { } v || v is string) continue;
            var name = prefix + JsonNamingPolicy.CamelCase.ConvertName(p.Name);
            switch (v) {
                case System.Collections.IDictionary dict:
                    foreach (System.Collections.DictionaryEntry e in dict) {
                        if (Check($"{name}[{e.Key}]", e.Value, out path)) return;
                    }
                    break;
                case System.Collections.IEnumerable list:
                    var i = 0;
                    foreach (var element in list) {
                        if (Check($"{name}[{i++}]", element, out path)) return;
                    }
                    break;
                default:
                    if (IsConfigObject(v)) {
                        FindNestedNull(v, name + ".", out path);
                        if (path is not null) return;
                    }
                    break;
            }
        }

        static bool Check(string at, object? element, out string? found) {
            found = null;
            if (element is null) {
                found = at;
            } else if (IsConfigObject(element)) {
                FindNestedNull(element, at + ".", out found);
            }
            return found is not null;
        }

        static bool IsConfigObject(object o) => o.GetType() is { IsClass: true } t && t != typeof(string) && t.Namespace?.StartsWith("System", StringComparison.Ordinal) != true;
    }

    /// <summary>Throws unless <paramref name="id"/> is free in <paramref name="kind"/> (and, for entities, in every entity kind).</summary>
    private static void EnsureFree(RailwayConfig c, ConfigKind kind, string id, string? except) {
        var kinds = EntityKinds.Contains(kind) ? EntityKinds : [kind];
        foreach (var k in kinds) {
            var comparer = ReferenceMap.IdComparer(k);
            var clash = Items(c, k).Select(IdOf).FirstOrDefault(i => comparer.Equals(i, id) && !(k == kind && i == except));
            if (clash is not null) throw new ConfigEditException($"{Noun(kind)} '{id}': id is already used by {Noun(k)} '{clash}'");
        }
    }

    private static int IndexOf(RailwayConfig c, ConfigKind kind, string id) {
        var comparer = ReferenceMap.IdComparer(kind);
        var items = Items(c, kind);
        for (var i = 0; i < items.Count; i++) {
            if (comparer.Equals(IdOf(items[i]), id)) return i;
        }
        throw new ConfigEditException($"no {Noun(kind)} '{id}'", EditFailure.NotFound);
    }

    private static List<object> Replace(IReadOnlyList<object> items, int index, object item) {
        var list = items.ToList();
        list[index] = item;
        return list;
    }

    /// <summary>The item of <paramref name="kind"/> with id <paramref name="id"/> (compared as the checker does), or null.</summary>
    public static object? Find(RailwayConfig c, ConfigKind kind, string id) {
        var comparer = ReferenceMap.IdComparer(kind);
        return Items(c, kind).FirstOrDefault(i => comparer.Equals(IdOf(i), id));
    }

    public static IReadOnlyList<object> Items(RailwayConfig c, ConfigKind kind) => kind switch {
        ConfigKind.Connections   => c.Connections,
        ConfigKind.Locos         => c.Locos,
        ConfigKind.Turnouts      => c.Turnouts,
        ConfigKind.Lights        => c.Lights,
        ConfigKind.Sensors       => c.Sensors,
        ConfigKind.Blocks        => c.Blocks,
        ConfigKind.SignalSystems => c.SignalSystems,
        ConfigKind.Signals       => c.Signals,
        ConfigKind.Routes        => c.Routes,
        _                        => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static RailwayConfig With(RailwayConfig c, ConfigKind kind, IReadOnlyList<object> items) => kind switch {
        ConfigKind.Connections   => c with { Connections = items.Cast<ConnectionConfig>().ToList() },
        ConfigKind.Locos         => c with { Locos = items.Cast<LocoConfig>().ToList() },
        ConfigKind.Turnouts      => c with { Turnouts = items.Cast<TurnoutConfig>().ToList() },
        ConfigKind.Lights        => c with { Lights = items.Cast<LightConfig>().ToList() },
        ConfigKind.Sensors       => c with { Sensors = items.Cast<SensorConfig>().ToList() },
        ConfigKind.Blocks        => c with { Blocks = items.Cast<BlockConfig>().ToList() },
        ConfigKind.SignalSystems => c with { SignalSystems = items.Cast<SignalSystemConfig>().ToList() },
        ConfigKind.Signals       => c with { Signals = items.Cast<MastConfig>().ToList() },
        ConfigKind.Routes        => c with { Routes = items.Cast<RouteConfig>().ToList() },
        _                        => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static Type ItemType(ConfigKind kind) => kind switch {
        ConfigKind.Connections   => typeof(ConnectionConfig),
        ConfigKind.Locos         => typeof(LocoConfig),
        ConfigKind.Turnouts      => typeof(TurnoutConfig),
        ConfigKind.Lights        => typeof(LightConfig),
        ConfigKind.Sensors       => typeof(SensorConfig),
        ConfigKind.Blocks        => typeof(BlockConfig),
        ConfigKind.SignalSystems => typeof(SignalSystemConfig),
        ConfigKind.Signals       => typeof(MastConfig),
        ConfigKind.Routes        => typeof(RouteConfig),
        _                        => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    public static string IdOf(object item) => item switch {
        ConnectionConfig x   => x.Id,
        LocoConfig x         => x.Id,
        AddressedConfig x    => x.Id,
        SensorConfig x       => x.Id,
        BlockConfig x        => x.Id,
        SignalSystemConfig x => x.Id,
        MastConfig x         => x.Id,
        RouteConfig x        => x.Id,
        _                    => throw new ArgumentOutOfRangeException(nameof(item), item.GetType().Name, null)
    };

    private static object WithId(object item, string id) => item switch {
        ConnectionConfig x   => x with { Id = id },
        LocoConfig x         => x with { Id = id },
        TurnoutConfig x      => x with { Id = id },
        LightConfig x        => x with { Id = id },
        SensorConfig x       => x with { Id = id },
        BlockConfig x        => x with { Id = id },
        SignalSystemConfig x => x with { Id = id },
        MastConfig x         => x with { Id = id },
        RouteConfig x        => x with { Id = id },
        _                    => throw new ArgumentOutOfRangeException(nameof(item), item.GetType().Name, null)
    };

    private static string Noun(ConfigKind kind) => kind switch {
        ConfigKind.Connections   => "connection",
        ConfigKind.Locos         => "loco",
        ConfigKind.Turnouts      => "turnout",
        ConfigKind.Lights        => "light",
        ConfigKind.Sensors       => "sensor",
        ConfigKind.Blocks        => "block",
        ConfigKind.SignalSystems => "signal system",
        ConfigKind.Signals       => "signal",
        ConfigKind.Routes        => "route",
        _                        => kind.ToString()
    };
}
