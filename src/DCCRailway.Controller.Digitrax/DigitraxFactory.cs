using System.IO.Ports;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Digitrax.Api;
using Serilog;

namespace DCCRailway.Controller.Digitrax;

/// <summary>The Digitrax LocoNet plugin: <see cref="DigitraxConnection"/> through a PR3/PR4/LocoBuffer or an LbServer.</summary>
[ConnectionPlugin(Name, Aliases = ["LocoNet", "Digitrax"], Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISignalService), typeof(ISensorService)], Settings = typeof(DigitraxSettings))]
public sealed class DigitraxFactory : IConnectionFactory {
    public const string Name = "DigitraxLocoNet";

    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = DigitraxSettings.Read(config);
        // A PR3 or LocoBuffer needs RTS/CTS flow control; a PR4 (USB) ignores it.
        return new DigitraxConnection(config, logger, ByteLinks.For(settings, Handshake.RequestToSend), settings.IsNetwork, settings.AnswerTime);
    }
}
