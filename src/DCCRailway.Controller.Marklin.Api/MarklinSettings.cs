using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.Marklin.Api;

/// <summary>
/// A Märklin Central Station 2 or 3's link: its network address and its CAN port (15731), and which protocol its turnouts and
/// lights are on: DCC, or Märklin Motorola (MM) for k83 decoders and the like.
/// </summary>
public sealed record MarklinSettings : LinkSettings, IConnectionSettings<MarklinSettings> {
    public const int DefaultNetworkPort = 15731;
    public const string Dcc = "DCC";
    public const string Motorola = "MM";

    public MarklinSettings() {
        Link = Network;
        NetworkPort = DefaultNetworkPort;
    }

    public override IReadOnlyList<string> Links => [Network];

    public override string Station => "Central Station";

    /// <summary>The protocol of turnouts and lights: <see cref="Dcc"/> or <see cref="Motorola"/>.</summary>
    public string Accessories { get; init; } = Dcc;

    public override IReadOnlyList<string> Problems() {
        var problems = base.Problems().ToList();
        if (!string.Equals(Accessories, Dcc, StringComparison.OrdinalIgnoreCase) && !string.Equals(Accessories, Motorola, StringComparison.OrdinalIgnoreCase))
            problems.Add($"unknown accessory protocol '{Accessories}' ({Dcc} or {Motorola})");
        return problems;
    }

    public static MarklinSettings Read(ConnectionConfig config) => ReadAs(config, new MarklinSettings());
}
