using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.Esu.Api;

/// <summary>An ESU ECoS's link: its network address and its PC interface's port (15471).</summary>
public sealed record EsuSettings : LinkSettings, IConnectionSettings<EsuSettings> {
    public const int DefaultNetworkPort = 15471;

    public EsuSettings() {
        Link = Network;
        NetworkPort = DefaultNetworkPort;
    }

    public override IReadOnlyList<string> Links => [Network];

    public override string Station => "ECoS";

    public static EsuSettings Read(ConnectionConfig config) => ReadAs(config, new EsuSettings());
}
