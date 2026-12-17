namespace DCCRailway.Service.Api;

// Wire records of the routes only the server offers (not the in-process dcc): pictures, event history, the machine's ports and
// plugins, connection tests and layouts.

/// <summary>The reply to setting or removing a loco's picture: the loco and its image path now (null: none), relative to the layout folder.</summary>
public sealed record LocoImageReply(string Loco, string? Image);
