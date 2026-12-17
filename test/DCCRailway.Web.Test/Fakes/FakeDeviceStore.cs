using DCCRailway.Web.State;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>The device's local storage, as a dictionary.</summary>
public sealed class FakeDeviceStore : IDeviceStore {
    public Dictionary<string, string> Values { get; } = [];

    public ValueTask<string?> GetAsync(string key) => ValueTask.FromResult(Values.TryGetValue(key, out var v) ? v : null);

    public ValueTask SetAsync(string key, string? value) {
        if (value is null) Values.Remove(key);
        else Values[key] = value;
        return ValueTask.CompletedTask;
    }
}
