namespace DCCRailway.Web.State;

/// <summary>
/// The style this device uses, kept in its local storage under <see cref="Key"/>. Each browser keeps its own. A pick naming a
/// style the layout no longer has shows Cobalt (<see cref="DCCRailway.Service.Config.Styles.Find"/>) but is kept, so the style comes
/// back if a style with that id is added again.
/// </summary>
public sealed class StyleChoice(IDeviceStore store) {
    public const string Key = "dcc.style";

    private Task? _loading;

    /// <summary>The style id this device picked, or null (none yet, or not yet read).</summary>
    public string? Id { get; private set; }

    /// <summary>Raised when <see cref="Id"/> changes, here or by <see cref="LoadAsync"/>.</summary>
    public event Action? Changed;

    /// <summary>Reads the pick from the device, once; later calls wait for the same read.</summary>
    public Task LoadAsync() => _loading ??= ReadAsync();

    private async Task ReadAsync() {
        var id = await store.GetAsync(Key);
        if (id == Id) return;
        Id = id;
        Changed?.Invoke();
    }

    /// <summary>Uses <paramref name="id"/> on this device from now on, and keeps it.</summary>
    public async Task UseAsync(string id) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _loading ??= Task.CompletedTask; // a pick made here wins over a read still to come
        Id = id;
        Changed?.Invoke();
        await store.SetAsync(Key, id);
    }

    /// <summary>The style this device uses, from the layout's own styles in <paramref name="config"/> (Cobalt when its pick is gone).</summary>
    public DCCRailway.Service.Config.StyleConfig Current(DCCRailway.Service.Api.ConfigSnapshot? config) => DCCRailway.Service.Config.Styles.Find(config?.Styles, Id);

    /// <summary>The words this device's style uses, with each sensor's own.</summary>
    public StateWords Words(DCCRailway.Service.Api.ConfigSnapshot? config) => StateWords.Of(Current(config), config?.Sensors);
}
