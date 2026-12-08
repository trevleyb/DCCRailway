using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Signals;

/// <summary>
/// One decoder address per head (e.g. NCE Light-It): sends the head's configured aspect number for the aspect name
/// with <see cref="ISignalService"/>. The decoder does any flashing itself, so the appearance is not used. Aspect names
/// in the head's map match case-insensitively with whitespace collapsed (<see cref="AspectNameComparer"/>).
/// </summary>
public sealed class AspectDecoderDriver : ISignalDriver {
    private readonly HeadConfig _head;
    private readonly IConnection _connection;
    private readonly int _address;
    private readonly Dictionary<string, int> _aspects;

    /// <exception cref="ArgumentException">the head has no address.</exception>
    public AspectDecoderDriver(HeadConfig head, IConnection connection) {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(connection);
        _head = head;
        _connection = connection;
        _address = head.Address ?? throw new ArgumentException($"signal head '{head.Name}': aspect-decoder needs an address", nameof(head));
        _aspects = new Dictionary<string, int>(AspectNameComparer.Instance);
        foreach (var (name, number) in head.Aspects ?? new Dictionary<string, int>()) _aspects.TryAdd(name, number);
    }

    /// <exception cref="InvalidOperationException">the head has no aspect number for <paramref name="aspect"/>.</exception>
    public Task ApplyAsync(string aspect, HeadAppearance appearance, CancellationToken ct) {
        if (!_aspects.TryGetValue(aspect, out var number) || number is < 0 or > byte.MaxValue) {
            throw new InvalidOperationException($"signal head '{_head.Name}': no aspect number for '{aspect}'");
        }
        return _connection.GetService<ISignalService>().SetAspectAsync(_address, (byte)number, ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
