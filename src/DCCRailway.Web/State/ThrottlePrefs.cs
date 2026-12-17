namespace DCCRailway.Web.State;

/// <summary>
/// What this device remembers about its throttles: the name its sessions show to others, and for each throttle (its slot:
/// <c>phone</c> for the throttle page, <c>run-1</c> and <c>run-2</c> on Run trains) the look it uses and the loco it last drove.
/// </summary>
public sealed class ThrottlePrefs(IDeviceStore store) {
    public const string DefaultName = "Web throttle";
    private const string NameKey = "dcc.throttle.name";

    public async ValueTask<string> NameAsync() => await store.GetAsync(NameKey) is { Length: > 0 } name ? name : DefaultName;

    public ValueTask SetNameAsync(string name) => store.SetAsync(NameKey, name);

    public ValueTask<string?> LookAsync(string slot) => store.GetAsync(Key(slot, "look"));

    public ValueTask SetLookAsync(string slot, string? look) => store.SetAsync(Key(slot, "look"), look);

    public ValueTask<string?> LocoAsync(string slot) => store.GetAsync(Key(slot, "loco"));

    public ValueTask SetLocoAsync(string slot, string? loco) => store.SetAsync(Key(slot, "loco"), loco);

    private static string Key(string slot, string what) => $"dcc.throttle.{slot}.{what}";
}
