using Microsoft.AspNetCore.Components.Server.Circuits;
using OssmSharp.Web.Control;

namespace OssmSharp.Web.Guest;

/// <summary>
/// Detaches the circuit's guest controller and triggers Stop when the Blazor circuit disconnects or closes.
/// </summary>
/// <param name="session">The guest control session.</param>
/// <param name="connection">The scoped circuit connection identity.</param>
public sealed class GuestCircuitHandler(IGuestControlSession session, IGuestConnectionContext connection) : CircuitHandler
{
    private readonly IGuestControlSession _session = session ?? throw new ArgumentNullException(nameof(session));
    private readonly IGuestConnectionContext _connection = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <inheritdoc />
    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        return _session.GuestDisconnectedAsync(_connection.ConnectionId);
    }

    /// <inheritdoc />
    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        return _session.GuestDisconnectedAsync(_connection.ConnectionId);
    }
}
