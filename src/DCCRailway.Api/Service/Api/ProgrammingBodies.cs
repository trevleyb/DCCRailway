using DCCRailway.Controller.Connections.Programming;

namespace DCCRailway.Service.Api;

/// <summary><c>POST /api/programming/read</c>: the CVs to read on the programming track (1 to 256 of them, each 1 to 1024).</summary>
/// <param name="Connection">Null: the default throttle connection if it can program, else the only one that can.</param>
public sealed record CvReadRequest(IReadOnlyList<int> Cvs, string? Connection = null);

/// <summary><c>POST /api/programming/write</c>: the values to write on the programming track; a CV may be listed once.</summary>
public sealed record CvWriteRequest(IReadOnlyList<CvValue> Writes, string? Connection = null);

/// <summary><c>POST /api/locos/{id}/cvs</c>: the values to write on the main to that loco (ops mode; nothing is read back).</summary>
public sealed record CvMainRequest(IReadOnlyList<CvValue> Writes);

/// <summary>Each CV's result, in the order asked, and the connection that did it.</summary>
public sealed record CvReply(string Connection, IReadOnlyList<CvResult> Results);

/// <summary>Each CV's result on the main, and the loco as it was named.</summary>
public sealed record CvMainReply(string Loco, IReadOnlyList<CvResult> Results);
