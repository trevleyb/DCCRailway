namespace DCCRailway.Controller.NCE.Web;

/// <summary>One AIU input: its pin (1–14), its sensor number, the sensor set up on it (its name, else its id) and on / off / not known.</summary>
public sealed record AiuInput(int Pin, int Number, string? Sensor, bool? Active);
