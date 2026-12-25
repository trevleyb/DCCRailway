using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Esu.Api;
using Serilog;

namespace DCCRailway.Controller.Esu;

/// <summary>The ESU ECoS plugin: <see cref="EsuConnection"/> over the network.</summary>
[ConnectionPlugin(Name, Aliases = ["ECoS", "ESU"], Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISensorService)], Settings = typeof(EsuSettings))]
public sealed class EsuFactory : IConnectionFactory {
    public const string Name = "EsuECoS";

    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = EsuSettings.Read(config);
        return new EsuConnection(config, logger, ByteLinks.For(settings), settings.AnswerTime);
    }
}
