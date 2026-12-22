namespace DCCRailway.Web.State;

/// <summary>The kinds of thing on the railway a component can watch.</summary>
public enum StateKind { Connection, Loco, Turnout, Light, Sensor, Block, Signal, Route, Config, Throttle, Turntable }

/// <summary>One item on the railway: its kind and its configured id (for a connection, the connection's name).</summary>
public readonly record struct StateKey(StateKind Kind, string Id);
