namespace DCCRailway.Controller.Actions.Commands;

/// <summary>Read the raw occupancy/status bytes of an AIU (sensor interface unit) by cab number.</summary>
public interface ICmdAiuRead : ICommand {
    byte Cab { get; set; }
}
