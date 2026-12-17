using System;
using DCCRailway.Controller.Adapters.Base;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE.Adapters;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.NCE.Connections;

[ConnectionPlugin("NCEPowerCab", Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISignalService), typeof(ISensorService)], Adapters = [NceAdapters.UsbSerial, NceAdapters.Serial])]
public sealed class NcePowerCabFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        return new NceConnection(config, logger, () => new NcePowerCab(logger), NceAdapters.Resolve(config, logger));
    }
}

[ConnectionPlugin("NCEPowerPro", Services = [typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
    typeof(ILightService), typeof(ISignalService), typeof(ISensorService)], Adapters = [NceAdapters.UsbSerial, NceAdapters.Serial])]
public sealed class NcePowerProFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        return new NceConnection(config, logger, () => new NcePowerPro(logger), NceAdapters.Resolve(config, logger));
    }
}

/// <summary>Maps <see cref="AdapterConfig.Type"/> to an NCE adapter. Each call of the returned factory makes a fresh, unopened adapter.</summary>
public static class NceAdapters {
    public const string UsbSerial = "NCEUSBSerial";
    public const string Serial = "NCESerial";

    public static Func<IAdapter> Resolve(ConnectionConfig config, ILogger logger) {
        ArgumentNullException.ThrowIfNull(config);
        var adapter = config.Adapter
                      ?? throw new ArgumentException($"Connection '{config.Name}' needs an adapter ({UsbSerial} or {Serial}).", nameof(config));
        var usb = string.Equals(adapter.Type, UsbSerial, StringComparison.OrdinalIgnoreCase);
        if (!usb && !string.Equals(adapter.Type, Serial, StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException(
                $"Connection '{config.Name}': unknown NCE adapter type '{adapter.Type}' (expected {UsbSerial} or {Serial}).", nameof(config));
        }
        if (string.IsNullOrWhiteSpace(adapter.Port)) {
            throw new ArgumentException($"Connection '{config.Name}': adapter {adapter.Type} needs a port.", nameof(config));
        }
        var port = adapter.Port;
        if (usb) return () => new NCEUSBSerial(logger, port, adapter.Baud, timeout: adapter.TimeoutMs);
        return () => new NCESerial(logger, port, adapter.Baud, timeout: adapter.TimeoutMs);
    }
}
