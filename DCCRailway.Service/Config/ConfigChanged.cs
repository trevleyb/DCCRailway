using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service.Config;

/// <summary>
/// Raised by the service once a new config snapshot is running (<see cref="RailwayService.ApplyConfigAsync"/>).
/// <see cref="Kinds"/> names what changed, by file name without <c>.json</c>: <c>connections</c>, <c>locos</c>,
/// <c>turnouts</c>, <c>lights</c>, <c>sensors</c>, <c>blocks</c>, <c>signal-systems</c>, <c>signals</c>, <c>routes</c>, and
/// <c>railway</c> (the settings), plus <c>rules</c> when a rule book changed. <see cref="Renames"/> are the batch's renames.
/// </summary>
/// <remarks>Here rather than with the connection events in the controller library, because <see cref="RenameRecord"/> is a
/// service type.</remarks>
public sealed record ConfigChanged(IReadOnlySet<string> Kinds, IReadOnlyList<RenameRecord> Renames) : RailwayEvent("");
