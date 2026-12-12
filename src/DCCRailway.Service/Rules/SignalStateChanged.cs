using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service.Rules;

/// <summary>
/// Raised by the service when what a mast's rules want, whether it is held, or whether it is in step (what it wants has
/// reached the hardware) changes, as <see cref="RailwayService.Signals"/> reports them. <see cref="SignalChanged"/> says
/// what was sent; this says what the rules want, also when it could not be sent. <c>EntityId</c> is the mast id.
/// </summary>
public sealed record SignalStateChanged(string MastId, string? Wanted, bool Held, bool InStep) : RailwayEvent("");
