using DCCRailway.Controller.Virtual.Api;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;

namespace DCCRailway.Controller.Virtual.Simulation;

[ConnectionPlugin("Simulator", Aliases = ["Virtual"], Services = [typeof(IPowerService), typeof(IThrottleService),
    typeof(ITurnoutService), typeof(ILightService), typeof(ISignalService), typeof(ISensorService)], Simulator = true, Settings = typeof(SimulatorSettings),
    Route = SimulatorEndpoints.Route, Endpoints = typeof(SimulatorEndpoints))]
public sealed class SimulatorFactory : IConnectionFactory {
    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) => new SimulatorConnection(config, logger);
}
