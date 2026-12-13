namespace DCCRailway.Service;

/// <summary>An id or address that does not name an entity of the expected kind. The CLI shows <see cref="Exception.Message"/> only.</summary>
public sealed class UnknownEntityException(string message) : Exception(message);
