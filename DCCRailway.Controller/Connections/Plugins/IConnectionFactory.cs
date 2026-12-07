using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Controller.Connections.Plugins;

public interface IConnectionFactory { IConnection Create(ConnectionConfig config, Serilog.ILogger logger); }
