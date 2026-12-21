namespace DCCRailway.Controller.Connections.Exceptions;

public sealed class ServiceNotSupportedException(string connection, string service)
    : Exception($"Connection '{connection}' does not support {Describe(service)}") {
    private static string Describe(string service) => service switch {
        "ILightService"    => "lights",
        "ITurnoutService"  => "turnouts",
        "IThrottleService" => "throttles",
        "ISignalService"   => "signals",
        "ISensorService"   => "sensors",
        "IPowerService"    => "power",
        "IProgrammingService" => "decoder programming",
        _                  => service
    };
}
