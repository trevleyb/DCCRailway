using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Web.State;

/// <summary>The throttle's rules that need no screen: which look, notches and speeds, horn and bell, functions and icons.</summary>
public static class Cab {
    /// <summary>The looks to choose from: the built-in ones, then the layout's own.</summary>
    public static IReadOnlyList<ThrottleConfig> Looks(ConfigSnapshot c) => [..ThrottleLooks.BuiltIn, ..c.Throttles ?? []];

    /// <summary>The look <paramref name="id"/>; Simple when there is none by that id (or none asked for).</summary>
    public static ThrottleConfig Look(ConfigSnapshot c, string? id) => Looks(c).FirstOrDefault(l => l.Id == id) ?? ThrottleLooks.BuiltIn[0];

    /// <summary>The speed notch <paramref name="notch"/> of <paramref name="notches"/> sends: 126 × n / notches, rounded.</summary>
    public static int SpeedOf(int notch, int notches) => (int)Math.Round(126.0 * notch / notches, MidpointRounding.AwayFromZero);

    /// <summary>The notch nearest <paramref name="speed"/>.</summary>
    public static int NotchOf(int speed, int notches) => (int)Math.Round(speed * (double)notches / 126.0, MidpointRounding.AwayFromZero);

    public static LocoFunction? Horn(LocoConfig loco) => Find(loco, "horn");

    public static LocoFunction? Bell(LocoConfig loco) => Find(loco, "bell");

    /// <summary>The loco's functions in number order; F0 to F12 (latching, labelled by number) when it lists none.</summary>
    public static IReadOnlyList<LocoFunction> Functions(LocoConfig loco) =>
        loco.Functions is { Count: > 0 } listed
            ? listed.OrderBy(f => f.Number).ToList()
            : Enumerable.Range(0, 13).Select(n => new LocoFunction(n, $"F{n}")).ToList();

    /// <summary>The Material icon an <see cref="LocoFunction.Icon"/> shows as; null for none.</summary>
    public static string? IconName(string? icon) => icon switch {
        "light"   => "lightbulb",
        "horn"    => "campaign",
        "bell"    => "notifications",
        "sound"   => "volume_up",
        "mute"    => "volume_off",
        "coupler" => "link",
        "brake"   => "do_not_disturb_on",
        "smoke"   => "cloud",
        "fan"     => "mode_fan",
        "dim"     => "brightness_low",
        "shunt"   => "swap_horiz",
        "door"    => "door_front",
        "generic" => "radio_button_checked",
        _         => null
    };

    /// <summary>Whether the look shows <paramref name="control"/>: its own list, else its cab's; stop always.</summary>
    public static bool Shows(ThrottleConfig look, string control) =>
        control == "stop" || (look.Controls ?? ThrottleLooks.DefaultControls(look.Cab)).Contains(control);

    /// <summary>The function whose icon is <paramref name="what"/>, else the one labelled so (case ignored).</summary>
    private static LocoFunction? Find(LocoConfig loco, string what) {
        var functions = loco.Functions ?? [];
        return functions.FirstOrDefault(f => f.Icon == what)
               ?? functions.FirstOrDefault(f => string.Equals(f.Label.Trim(), what, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The direction in words, as the throttle shows it: "Not known" while the link is down or the speed is not known,
    /// "Stopped" at 0, else "Forward" or "Reverse".</summary>
    public static string DirectionWords(bool live, DCCRailway.Service.Api.LocoSnapshot? loco) =>
        !live || loco is not { Speed: { } speed } ? "Not known"
        : speed == 0 ? "Stopped"
        : loco.Direction switch {
            DCCRailway.Common.Types.DCCDirection.Forward => "Forward", DCCRailway.Common.Types.DCCDirection.Reverse => "Reverse", _ => "Not known"
        };

    /// <summary>Under the loco's name: its road and number (when it has them), then its address.</summary>
    public static string SubLine(DCCRailway.Service.Config.LocoConfig loco) {
        var road = string.Join(" ", new[] { loco.Road, loco.RoadNumber }.Where(t => !string.IsNullOrWhiteSpace(t)));
        return road.Length == 0 ? $"address {loco.Address}" : $"{road} · address {loco.Address}";
    }
}
