using System;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE.Adapters;
using DCCRailway.Controller.NCE.Api;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.NCE.Connections;

[ConnectionPlugin("NCEPowerCab", Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISignalService), typeof(ISensorService)], Adapters = [NceAdapters.UsbSerial, NceAdapters.Serial], Settings = typeof(NceSettings), Route = NceEndpoints.Route, Endpoints = typeof(NceEndpoints))]
public sealed class NcePowerCabFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        return new NceConnection(config, logger, () => new NcePowerCab(logger), NceAdapters.Resolve(config, logger));
    }
}

[ConnectionPlugin("NCEPowerPro", Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISignalService), typeof(ISensorService)], Adapters = [NceAdapters.UsbSerial, NceAdapters.Serial], Settings = typeof(NceSettings), Route = NceEndpoints.Route, Endpoints = typeof(NceEndpoints))]
public sealed class NcePowerProFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        return new NceConnection(config, logger, () => new NcePowerPro(logger), NceAdapters.Resolve(config, logger));
    }
}

/// <summary>A packet analyser on a serial port: listens only, so it offers no services.</summary>
[ConnectionPlugin("NCEPacketAnalyser", Aliases = ["PacketAnalyser"], Services = [], Adapters = ["Serial"],
    Settings = typeof(NcePacketAnalyserSettings), ListenOnly = true)]
public sealed class NcePacketAnalyserFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = NcePacketAnalyserSettings.Read(config);
        if (settings.Problems() is [var problem, ..]) throw new ArgumentException($"Connection '{config.Name}': {problem}.", nameof(config));
        return new NcePacketAnalyserConnection(config, logger, () => new AnalyserSerialPort(settings.Port!, settings.Baud));
    }
}

/// <summary>Maps <see cref="NceSettings.Adapter"/> to an NCE adapter. Each call of the returned factory makes a fresh, unopened adapter.</summary>
public static class NceAdapters {
    public const string UsbSerial = NceSettings.UsbSerial;
    public const string Serial = NceSettings.Serial;

    public static Func<IAdapter> Resolve(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var settings = NceSettings.Read(config);
        if (settings.Problems() is [var problem, ..]) throw new ArgumentException($"Connection '{config.Name}': {problem}.", nameof(config));
        var port = settings.Port!;
        if (string.Equals(settings.Adapter, UsbSerial, StringComparison.OrdinalIgnoreCase)) {
            return () => new NCEUSBSerial(logger, port, settings.Baud, timeout: settings.TimeoutMs);
        }
        return () => new NCESerial(logger, port, settings.Baud, timeout: settings.TimeoutMs);
    }
}
