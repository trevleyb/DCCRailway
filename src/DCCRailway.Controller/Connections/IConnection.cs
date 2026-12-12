using System.Diagnostics.CodeAnalysis;
using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Controller.Connections;

public interface IConnection : IAsyncDisposable {
    string Name { get; }
    string Plugin { get; }
    ConnectionState State { get; }
    IReadOnlyCollection<Type> Services { get; }
    event EventHandler<RailwayEvent>? EventRaised;
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    bool TryGetService<T>([NotNullWhen(true)] out T? service) where T : class;
    /// <exception cref="Exceptions.ServiceNotSupportedException"/>
    T GetService<T>() where T : class;
}
