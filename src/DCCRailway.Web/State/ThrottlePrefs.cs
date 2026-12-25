namespace DCCRailway.Web.State;

/// <summary>
/// What this device remembers about its throttles: the name its sessions show to others, the list of its throttles (R12: one list,
/// stacked on Run trains and all shown on the Throttle page), and for each throttle (its slot) the look it uses and the loco it last
/// drove. Slots are <c>t1</c>, <c>t2</c>…; the driver page uses <c>phone</c> on its own.
/// </summary>
public sealed class ThrottlePrefs(IDeviceStore store) {
    public const string DefaultName = "Web throttle";
    private const string NameKey = "dcc.throttle.name";
    private const string ListKey = "dcc.throttle.list";

    /// <summary>The most throttles one device keeps.</summary>
    public const int Most = 8;

    /// <summary>
    /// The slots of this device's throttles, in order; never empty. A damaged list (blanks, the same slot twice) is mended. A device
    /// from before the list (R13) has the loco and look it remembered for Run trains' two throttles and the Throttle page's copied
    /// into slots of their own; the old keys stay, so the driver page keeps its <c>phone</c>.
    /// </summary>
    public async ValueTask<IReadOnlyList<string>> SlotsAsync() {
        if (await store.GetAsync(ListKey) is { } kept) {
            var slots = kept.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(Most).ToList();
            if (slots.Count > 0) return slots;
        }
        List<string> made = [];
        foreach (var old in (string[])["run-1", "run-2", "phone"]) {
            var (loco, look) = (await LocoAsync(old), await LookAsync(old));
            if (loco is null && look is null) continue;
            var slot = $"t{made.Count + 1}";
            await SetLocoAsync(slot, loco);
            await SetLookAsync(slot, look);
            made.Add(slot);
        }
        if (made.Count == 0) made.Add("t1");
        await store.SetAsync(ListKey, string.Join(',', made));
        return made;
    }

    /// <summary>Adds a throttle at the end and gives its slot; the last slot when there are <see cref="Most"/> already.</summary>
    public async ValueTask<string> AddAsync() {
        var slots = await SlotsAsync();
        if (slots.Count >= Most) return slots[^1];
        var next = 1 + slots.Select(s => s.StartsWith('t') && int.TryParse(s[1..], out var n) ? n : 0).Max();
        var slot = $"t{next}";
        await store.SetAsync(ListKey, string.Join(',', slots.Append(slot)));
        return slot;
    }

    /// <summary>Removes a throttle and forgets its loco and look; the last one is kept.</summary>
    public async ValueTask RemoveAsync(string slot) {
        var slots = await SlotsAsync();
        if (slots.Count <= 1 || !slots.Contains(slot)) return;
        await SetLocoAsync(slot, null);
        await SetLookAsync(slot, null);
        await store.SetAsync(ListKey, string.Join(',', slots.Where(s => s != slot)));
    }

    public async ValueTask<string> NameAsync() => await store.GetAsync(NameKey) is { Length: > 0 } name ? name : DefaultName;

    public ValueTask SetNameAsync(string name) => store.SetAsync(NameKey, name);

    public ValueTask<string?> LookAsync(string slot) => store.GetAsync(Key(slot, "look"));

    public ValueTask SetLookAsync(string slot, string? look) => store.SetAsync(Key(slot, "look"), look);

    public ValueTask<string?> LocoAsync(string slot) => store.GetAsync(Key(slot, "loco"));

    public ValueTask SetLocoAsync(string slot, string? loco) => store.SetAsync(Key(slot, "loco"), loco);

    private static string Key(string slot, string what) => $"dcc.throttle.{slot}.{what}";
}
