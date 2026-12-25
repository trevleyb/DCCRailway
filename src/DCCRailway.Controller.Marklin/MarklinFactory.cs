using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Marklin.Api;
using Serilog;

namespace DCCRailway.Controller.Marklin;

/// <summary>The Märklin Central Station 2/3 plugin: <see cref="MarklinConnection"/> over the network.</summary>
[ConnectionPlugin(Name, Aliases = ["CS2", "CS3", "Marklin"], Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISensorService)], Settings = typeof(MarklinSettings))]
public sealed class MarklinFactory : IConnectionFactory {
    public const string Name = "MarklinCS";

    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = MarklinSettings.Read(config);
        var motorola = string.Equals(settings.Accessories, MarklinSettings.Motorola, StringComparison.OrdinalIgnoreCase);
        return new MarklinConnection(config, logger, ByteLinks.For(settings), motorola, settings.AnswerTime);
    }
}
