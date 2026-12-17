namespace OssmSharp.Web.Guest;

/// <summary>
/// Provides a stable per-circuit guest connection identifier shared between the page and its circuit handler.
/// </summary>
public interface IGuestConnectionContext
{
    /// <summary>
    /// Gets the unique identifier for this guest Blazor circuit.
    /// </summary>
    string ConnectionId { get; }
}

internal sealed class GuestConnectionContext : IGuestConnectionContext
{
    public string ConnectionId { get; } = Guid.NewGuid().ToString("N");
}
