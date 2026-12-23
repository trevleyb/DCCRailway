using System.Text.Json;
using System.Text.RegularExpressions;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>A light switch's four positions (prototype §1d: OFF DIM BRT DITCH).</summary>
public enum LightPosition { Off, Dim, Bright, Ditch }

/// <summary>The functions one light switch works: the lights themselves, and the dim and ditch functions; each may be not set.</summary>
public sealed record LightSwitch(int? Base, int? Dim, int? Ditch) {
    /// <summary>What a position sends, in order (base, dim, ditch); a function not set is left out.</summary>
    public (int Number, bool On)[] Functions(LightPosition position) {
        var wanted = new (int? Number, bool On)[] {
            (Base, position != LightPosition.Off),
            (Dim, position == LightPosition.Dim),
            (Ditch, position == LightPosition.Ditch),
        };
        return wanted.Where(w => w.Number is not null).Select(w => (w.Number!.Value, w.On)).ToArray();
    }

    /// <summary>The position the loco's function states show: base off is OFF, ditch on DITCH, dim on DIM, else BRT.</summary>
    public LightPosition PositionOf(IReadOnlyDictionary<int, bool>? states) {
        bool On(int? n) => n is { } f && states is not null && states.TryGetValue(f, out var on) && on;
        if (Base is not null && !On(Base)) return LightPosition.Off;
        if (On(Ditch)) return LightPosition.Ditch;
        if (On(Dim)) return LightPosition.Dim;
        return Base is null ? LightPosition.Off : LightPosition.Bright;
    }

    public bool IsSet => Base is not null || Dim is not null || Ditch is not null;

    internal LightSwitch For(ISet<int> has) => new(Keep(Base, has), Keep(Dim, has), Keep(Ditch, has));

    internal static int? Keep(int? n, ISet<int> has) => n is { } f && has.Contains(f) ? f : null;
}

/// <summary>How heavy the train feels: the server's momentum, 0 to 10 (R7a), by name.</summary>
public static class MomentumPresets {
    public static readonly IReadOnlyList<(string Id, string Name, int Value)> All = [
        ("none", "None", 0), ("light", "Light", 2), ("medium", "Medium", 4), ("freight", "Heavy freight", 7), ("unit", "Unit train", 10),
    ];

    public const string Default = "medium";

    public static int ValueOf(string? id) => All.FirstOrDefault(p => p.Id == id).Value;
}

/// <summary>
/// What each control of the diesel cab sends (R7c, prototype §1d ⚙): the horn, bell and aux buttons, the two light switches, three
/// small buttons either side of the display, how many notches the throttle has and the speed step its top notch asks for, and the
/// momentum. Kept on this device for one loco or for every diesel (<see cref="DieselSetups"/>).
/// </summary>
public sealed record DieselSetup(int? Horn, int? Bell, int? Aux, LightSwitch Front, LightSwitch Rear, IReadOnlyList<int?> Left,
                                 IReadOnlyList<int?> Right, int Notches, int TopSpeed, string Momentum) {
    public const int Side = 3, MaxTopSpeed = 126;

    /// <summary>The speed step notch <paramref name="notch"/> asks for (0: IDLE).</summary>
    public int TargetSpeed(int notch) =>
        notch <= 0 ? 0 : (int)Math.Round((double)TopSpeed * Math.Min(notch, Notches) / Notches, MidpointRounding.AwayFromZero);

    /// <summary>This setup for <paramref name="loco"/>: a function the loco does not have is not set.</summary>
    public DieselSetup For(LocoConfig loco) {
        var has = (loco.Functions ?? []).Select(f => f.Number).ToHashSet();
        return this with {
            Horn = LightSwitch.Keep(Horn, has), Bell = LightSwitch.Keep(Bell, has), Aux = LightSwitch.Keep(Aux, has),
            Front = (Front ?? new(null, null, null)).For(has), Rear = (Rear ?? new(null, null, null)).For(has),
            Left = Pad(Left).Select(n => LightSwitch.Keep(n, has)).ToList(), Right = Pad(Right).Select(n => LightSwitch.Keep(n, has)).ToList(),
            Notches = Math.Clamp(Notches, 1, ThrottleLooks.MaxNotches), TopSpeed = Math.Clamp(TopSpeed, 1, MaxTopSpeed),
            Momentum = MomentumPresets.All.Any(p => p.Id == Momentum) ? Momentum : MomentumPresets.Default,
        };
    }

    /// <summary>The setup a loco starts with: the controls found by the words in its function names, the other keys on the side buttons.</summary>
    public static DieselSetup Defaults(LocoConfig loco, ThrottleConfig look) {
        var fns = (loco.Functions ?? []).OrderBy(f => f.Number).ToList();
        int? Named(params string[] words) => fns.FirstOrDefault(f => words.Any(w => HasWord(f.Label, w)))?.Number;
        var horn = Named("horn");
        var bell = Named("bell");
        var aux = Named("dyn", "dynamic");
        var front = new LightSwitch(fns.Any(f => f.Number == 0) ? 0 : null, Named("dim"), Named("ditch"));
        var rear = new LightSwitch(Named("rear"), null, null);
        var used = new[] { horn, bell, aux, front.Base, front.Dim, front.Ditch, rear.Base }.OfType<int>().ToHashSet();
        var others = fns.Where(f => f.Number > 2 && !used.Contains(f.Number)).Select(f => (int?)f.Number).ToList();
        return new DieselSetup(horn, bell, aux, front, rear, Pad(others.Take(Side).ToList()), Pad(others.Skip(Side).Take(Side).ToList()),
                               look.Notches ?? ThrottleLooks.DefaultNotches, MaxTopSpeed, MomentumPresets.Default);
    }

    private static IReadOnlyList<int?> Pad(IReadOnlyList<int?>? list) =>
        Enumerable.Range(0, Side).Select(i => list is not null && i < list.Count ? list[i] : null).ToList();

    private static bool HasWord(string label, string word) => Regex.IsMatch(label, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase);
}

/// <summary>The diesel setups on this device: a loco's own, else the one for every diesel, else the loco's defaults.</summary>
public sealed class DieselSetups(IDeviceStore store) {
    private const string Every = "*";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public event Action? Changed;

    public async ValueTask<DieselSetup> ForAsync(LocoConfig loco, ThrottleConfig look) {
        var setup = await ReadAsync(loco.Id) ?? await ReadAsync(Every) ?? DieselSetup.Defaults(loco, look);
        return setup.For(loco);
    }

    /// <summary>Keeps <paramref name="setup"/> for the loco <paramref name="locoId"/>, or for every diesel when null.</summary>
    public async ValueTask SaveAsync(string? locoId, DieselSetup setup) {
        await store.SetAsync(Key(locoId ?? Every), JsonSerializer.Serialize(setup, Json));
        Changed?.Invoke();
    }

    private async ValueTask<DieselSetup?> ReadAsync(string id) {
        if (await store.GetAsync(Key(id)) is not { Length: > 0 } text) return null;
        try {
            return JsonSerializer.Deserialize<DieselSetup>(text, Json);
        } catch (JsonException) {
            return null; // unreadable: as if none were kept
        }
    }

    private static string Key(string id) => "diesel:" + id;
}
