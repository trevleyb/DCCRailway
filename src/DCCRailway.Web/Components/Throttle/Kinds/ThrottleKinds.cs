using DCCRailway.Service.Config;

namespace DCCRailway.Web.Components.Throttle.Kinds;

/// <summary>
/// A kind of throttle (spec: throttles are plug-ins): the cab it draws for a look's <see cref="ThrottleConfig.Cab"/>, its body (the
/// controls under the shared card head, on a computer, a phone and in full screen) and its own part of the ⚙ settings. A new kind
/// is one more entry in <see cref="ThrottleKinds.All"/>; the card, the session and the loco picker are the panel's, not the kind's.
/// </summary>
public interface IThrottleKind {
    /// <summary>The cab id (<see cref="ThrottleLooks.Cabs"/>).</summary>
    string Cab { get; }

    string Name { get; }

    /// <summary>The body component; it takes every parameter in <see cref="ThrottleKinds.BodyParameters"/>.</summary>
    Type Body { get; }

    /// <summary>Its own settings under ⚙ (taking <c>Config</c> and <c>Look</c>); null when it has none.</summary>
    Type? Settings { get; }
}

/// <summary>The kinds, in one place.</summary>
public static class ThrottleKinds {
    private sealed record Kind(string Cab, string Name, Type Body, Type? Settings = null) : IThrottleKind;

    /// <summary>What the panel gives every kind's body.</summary>
    public static readonly IReadOnlyList<string> BodyParameters = ["Loco", "Config", "Look", "Enabled", "Driver", "Send", "Failed", "FullScreen"];

    public static readonly IReadOnlyList<IThrottleKind> All = [
        new Kind(ThrottleLooks.Simple, "Simple", typeof(SimpleCab)),
        new Kind(ThrottleLooks.Diesel, "Diesel cab", typeof(DieselCab), typeof(DieselSettings)),
        new Kind(ThrottleLooks.Functions, "Functions", typeof(FunctionsCab)),
    ];

    /// <summary>The kind for <paramref name="cab"/>; an unknown cab draws as simple.</summary>
    public static IThrottleKind For(string? cab) => All.FirstOrDefault(k => k.Cab == cab) ?? All[0];
}
