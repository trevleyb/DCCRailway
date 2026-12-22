using DCCRailway.Controller.Connections.Programming;

namespace DCCRailway.Service.Api;

/// <summary>One choice of a <see cref="DecoderSetting.Choice"/> setting: the value it writes (after the mask) and its words.</summary>
public sealed record DecoderChoice(int Value, string Label);

/// <summary>
/// One setting of a decoder, read from its definition file, in plain words with its CVs alongside. <see cref="Cvs"/> are the CVs it
/// uses, in the order they are written: one CV, or CV n and n+1 for a long address, or the low then the high CV of a split value.
/// <see cref="Mask"/> picks this setting's bits of the (first) CV, first character bit 7 (<c>XXVXXXXX</c> is bit 5); <see cref="HighMask"/>
/// those of a split value's high CV.
/// </summary>
public sealed record DecoderSetting(string Item, string Label, string Kind, IReadOnlyList<int> Cvs, string Mask, int Min, int Max,
                                    int? Default, IReadOnlyList<DecoderChoice> Choices, string? Comment, string? HighMask = null, bool ReadOnly = false,
                                    int Factor = 1, int Offset = 0) {
    public const string Number = "number", Hex = "hex", Choice = "choice", ShortAddress = "short-address",
                        LongAddress = "long-address", Split = "split";
}

/// <summary>A decoder model a definition file describes. <see cref="Id"/> is <c>"&lt;file name without .xml&gt;:&lt;model&gt;"</c>.</summary>
public sealed record DecoderInfo(string Id, string Manufacturer, int? ManufacturerId, string Family, string Model, int? LowVersion, int? HighVersion);

/// <summary>Every setting the app can show for a decoder, in the file's order; <see cref="LeftOut"/> counts those it cannot show yet.</summary>
public sealed record DecoderDefinition(DecoderInfo Decoder, IReadOnlyList<DecoderSetting> Settings, int LeftOut);

/// <summary>The decoders in the folder the server reads (<see cref="Folder"/>, null when none was found, with <see cref="Problem"/> saying why).</summary>
public sealed record DecodersReply(string? Folder, string? Problem, IReadOnlyList<DecoderInfo> Decoders);

/// <summary>A saved copy to make: the CV values, the decoder definition they were read with (an id), and a note.</summary>
public sealed record CvSnapshotRequest(IReadOnlyList<CvValue> Cvs, string? Decoder = null, string? Note = null);

/// <summary>A saved copy of a loco's decoder values, as stored in <c>cv-snapshots/&lt;Name&gt;.json</c>.</summary>
public sealed record CvSnapshot(string Name, string Loco, int Address, DateTimeOffset SavedAt, string? Decoder, string? Note, IReadOnlyList<CvValue> Cvs);

/// <summary>A saved copy as listed: without its values.</summary>
public sealed record CvSnapshotSummary(string Name, DateTimeOffset SavedAt, string? Decoder, string? Note, int Count);
