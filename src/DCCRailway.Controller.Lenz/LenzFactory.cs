using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Lenz.Api;
using Serilog;

namespace DCCRailway.Controller.Lenz;

/// <summary>The Lenz XpressNet plugin: <see cref="LenzConnection"/> through an LI-USB, LI101F or LI-USB-Ethernet.</summary>
[ConnectionPlugin(Name, Aliases = ["XpressNet", "Lenz"], Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISensorService)], Settings = typeof(LenzSettings))]
public sealed class LenzFactory : IConnectionFactory {
    public const string Name = "LenzXpressNet";

    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = LenzSettings.Read(config);
        return new LenzConnection(config, logger, ByteLinks.For(settings), settings.HasHeader, settings.AnswerTime);
    }
}
