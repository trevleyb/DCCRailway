namespace DCCRailway.Service.Import;

/// <summary>A file an importer cannot read, or a connection it cannot use. The message is shown to the user as it is.</summary>
public sealed class ImportFormatException(string message) : Exception(message);
