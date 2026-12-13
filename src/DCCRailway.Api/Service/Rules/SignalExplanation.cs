namespace DCCRailway.Service.Rules;

/// <summary>The rule that chose a mast's aspect: its book (the one defining the pattern), pattern and line.
/// <see cref="Line"/> is null when no rule matched, so the mast shows its book's stop aspect.</summary>
public sealed record SignalReason(string Book, string Pattern, int? Line);

/// <summary>
/// Why a mast shows what it shows. <see cref="Aspect"/> is the aspect the engine wants (null when it wants none yet);
/// <see cref="InStep"/> is false when that aspect hasn't reached the hardware. <see cref="Slots"/> maps each slot to
/// "id = value" as last read (e.g. "B = occupied", "tortoise-1 = normal", "B-east = Stop", "B = unknown").
/// <see cref="Error"/> is why the mast's last evaluation failed (it then shows its book's stop aspect), or null.
/// </summary>
public sealed record SignalExplanation(string Mast, string? Aspect, bool Held, bool InStep,
    SignalReason? Reason, IReadOnlyDictionary<string, string> Slots, string? Error = null);
