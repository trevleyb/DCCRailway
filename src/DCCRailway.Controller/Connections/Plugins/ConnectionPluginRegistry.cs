using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DCCRailway.Controller.Connections.Config;
using Serilog;

namespace DCCRailway.Controller.Connections.Plugins;

public sealed record PluginInfo(string Name, IReadOnlyList<string> Aliases, Type FactoryType, IReadOnlyList<Type> Services) {
    /// <summary>The <c>adapter.type</c> values it accepts (<see cref="ConnectionPluginAttribute.Adapters"/>).</summary>
    public IReadOnlyList<string> Adapters { get; init; } = [];

    /// <summary>True for a simulator (<see cref="ConnectionPluginAttribute.Simulator"/>).</summary>
    public bool Simulator { get; init; }

    /// <summary>True for a connection that only listens (<see cref="ConnectionPluginAttribute.ListenOnly"/>).</summary>
    public bool ListenOnly { get; init; }

    /// <summary>The plugin's own settings type (<see cref="ConnectionPluginAttribute.Settings"/>); null for none.</summary>
    public Type? SettingsType { get; init; }

    /// <summary>The route of its own endpoints (<see cref="ConnectionPluginAttribute.Route"/>); null for none.</summary>
    public string? Route { get; init; }

    /// <summary>Its own endpoints (<see cref="ConnectionPluginAttribute.Endpoints"/>); null for none.</summary>
    public Type? EndpointsType { get; init; }
}

/// <summary>Discovers <see cref="ConnectionPluginAttribute"/>-marked factories and creates connections from config.</summary>
public sealed class ConnectionPluginRegistry(ILogger logger) {
    private readonly Lock _sync = new();
    private readonly List<PluginInfo> _plugins = [];
    private readonly Dictionary<string, PluginInfo> _byKey = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<PluginInfo> Plugins {
        get { lock (_sync) return _plugins.ToArray(); }
    }

    public void Register(Type factoryType) {
        ArgumentNullException.ThrowIfNull(factoryType);
        var attr = factoryType.GetCustomAttribute<ConnectionPluginAttribute>(false)
                   ?? throw new ArgumentException($"{factoryType.FullName} lacks [ConnectionPlugin].", nameof(factoryType));
        if (!typeof(IConnectionFactory).IsAssignableFrom(factoryType) || factoryType.IsAbstract || factoryType.IsInterface) {
            throw new ArgumentException($"{factoryType.FullName} is not a concrete IConnectionFactory.", nameof(factoryType));
        }
        if (factoryType.GetConstructor(Type.EmptyTypes) is null) {
            throw new ArgumentException($"{factoryType.FullName} needs a public parameterless constructor.", nameof(factoryType));
        }

        if (attr.Settings is { } settingsType && (!typeof(IConnectionSettings).IsAssignableFrom(settingsType) || ReadMethod(settingsType) is null)) {
            throw new ArgumentException($"{factoryType.FullName}: settings type {settingsType.FullName} is not an IConnectionSettings<TSelf>.", nameof(factoryType));
        }
        if (attr.Endpoints is { } endpoints) {
            if (!typeof(IConnectionEndpoints).IsAssignableFrom(endpoints) || endpoints.GetConstructor(Type.EmptyTypes) is null) {
                throw new ArgumentException($"{factoryType.FullName}: {endpoints.FullName} is not an IConnectionEndpoints with a parameterless constructor.", nameof(factoryType));
            }
            if (attr.Route is not { Length: > 0 } route || !route.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) {
                throw new ArgumentException($"{factoryType.FullName}: its endpoints need a lower-case route.", nameof(factoryType));
            }
        }
        var info = new PluginInfo(attr.Name, attr.Aliases, factoryType, attr.Services) {
            Adapters = attr.Adapters, Simulator = attr.Simulator, ListenOnly = attr.ListenOnly, SettingsType = attr.Settings, Route = attr.Route, EndpointsType = attr.Endpoints
        };
        var keys = new[] { attr.Name }.Concat(attr.Aliases).ToArray();

        lock (_sync) {
            foreach (var key in keys) {
                if (_byKey.TryGetValue(key, out var existing)) {
                    throw new ArgumentException($"Plugin name/alias '{key}' is already registered by {existing.FactoryType.FullName}.", nameof(factoryType));
                }
            }
            if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Length) {
                throw new ArgumentException($"{factoryType.FullName} repeats a name/alias.", nameof(factoryType));
            }
            foreach (var key in keys) _byKey[key] = info;
            _plugins.Add(info);
        }
    }

    /// <summary>The connection's settings as its plugin reads them; null for a plugin with no settings type.</summary>
    /// <exception cref="ArgumentException">an unknown plugin.</exception>
    /// <exception cref="FormatException">the settings are not of the plugin's shape.</exception>
    public IConnectionSettings? Settings(ConnectionConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (!TryGet(config.Plugin, out var info)) throw new ArgumentException($"unknown plugin '{config.Plugin}'", nameof(config));
        if (info.SettingsType is not { } type) return null;
        try {
            return (IConnectionSettings)ReadMethod(type)!.Invoke(null, [config])!;
        } catch (TargetInvocationException ex) when (ex.InnerException is { } inner) {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
            throw;
        }
    }

    /// <summary>
    /// The keys in the connection's <c>settings</c> object that its plugin's settings type does not read (a misspelling, say),
    /// as paths (<c>aius</c>, <c>aiu[0].interval</c>); keys compare without case. Empty for a plugin with no settings type or a
    /// connection without a settings object.
    /// </summary>
    public IReadOnlyList<string> UnreadSettings(ConnectionConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (!TryGet(config.Plugin, out var info) || info.SettingsType is not { } type) return [];
        if (config.Settings is not { ValueKind: System.Text.Json.JsonValueKind.Object } json) return [];
        var unread = new List<string>();
        Unread(json, type, "", unread);
        return unread;
    }

    private static void Unread(System.Text.Json.JsonElement json, Type type, string path, List<string> unread) {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (json.ValueKind == System.Text.Json.JsonValueKind.Array && ElementType(type) is { } element) {
            var i = 0;
            foreach (var item in json.EnumerateArray()) Unread(item, element, $"{path}[{i++}]", unread);
            return;
        }
        if (json.ValueKind != System.Text.Json.JsonValueKind.Object || type.IsPrimitive || type == typeof(string) || type.IsEnum) return;
        var properties = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
            if (p.GetIndexParameters().Length > 0 || p.SetMethod is null) continue;
            if (p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is not null) continue;
            properties[p.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name ?? p.Name] = p.PropertyType;
        }
        foreach (var property in json.EnumerateObject()) {
            var at = path.Length == 0 ? property.Name : $"{path}.{property.Name}";
            if (properties.TryGetValue(property.Name, out var propertyType)) Unread(property.Value, propertyType, at, unread);
            else unread.Add(at);
        }
    }

    /// <summary>The element type of an array or a generic list type; null for any other.</summary>
    private static Type? ElementType(Type type) {
        if (type.IsArray) return type.GetElementType();
        if (type == typeof(string)) return null;
        return type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && type.GetGenericArguments() is [var element] ? element : null;
    }

    private static MethodInfo? ReadMethod(Type settingsType) =>
        settingsType.GetMethod("Read", BindingFlags.Public | BindingFlags.Static, [typeof(ConnectionConfig)]) is { } m
        && settingsType.IsAssignableFrom(m.ReturnType) ? m : null;

    public int ScanFolder(string folder, string pattern = "DCCRailway.Controller.*.dll") {
        if (!Directory.Exists(folder)) return 0;
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(folder, pattern)) {
            Type[] types;
            try {
                var assembly = Assembly.LoadFrom(file);
                try {
                    types = assembly.GetTypes();
                } catch (ReflectionTypeLoadException ex) {
                    types = ex.Types.Where(t => t is not null).ToArray()!;
                }
            } catch (Exception ex) {
                logger.Warning(ex, "Skipping plugin assembly {File}", file);
                continue;
            }

            foreach (var type in types) {
                // Any failure (a bad attribute, a type that will not load) skips just this type.
                try {
                    if (type.IsAbstract || type.IsInterface || type.GetCustomAttribute<ConnectionPluginAttribute>(false) is null) continue;
                    lock (_sync) {
                        if (_plugins.Any(p => p.FactoryType == type)) continue;
                    }
                    Register(type);
                    count++;
                } catch (Exception ex) {
                    logger.Warning(ex, "Skipping plugin type {Type}", type.FullName);
                }
            }
        }
        return count;
    }

    public bool TryGet(string nameOrAlias, [NotNullWhen(true)] out PluginInfo? info) {
        lock (_sync) {
            if (nameOrAlias is not null && _byKey.TryGetValue(nameOrAlias, out info)) return true;
        }
        info = null;
        return false;
    }

    public IConnection Create(ConnectionConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (!TryGet(config.Plugin, out var info)) {
            var known = string.Join(", ", Plugins.Select(p => p.Name).Order(StringComparer.OrdinalIgnoreCase));
            throw new ArgumentException($"Unknown plugin '{config.Plugin}'. Known: {known}");
        }
        var factory = (IConnectionFactory)Activator.CreateInstance(info.FactoryType)!;
        return factory.Create(config, logger.ForContext("Connection", config.Name));
    }
}
