using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.DccEx.Api;
using Serilog;

namespace DCCRailway.Controller.DccEx;

/// <summary>The DCC-EX plugin: <see cref="DccExConnection"/> over the link its settings give.</summary>
[ConnectionPlugin(Name, Aliases = ["DCC-EX"], Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISignalService), typeof(ISensorService), typeof(IProgrammingService)],
    Settings = typeof(DccExSettings))]
public sealed class DccExFactory : IConnectionFactory {
    public const string Name = "DCCEX";

    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = DccExSettings.Read(config);
        return new DccExConnection(config, logger, ByteLinks.For(settings), settings.AnswerTime);
    }
}
