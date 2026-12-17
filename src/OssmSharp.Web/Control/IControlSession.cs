namespace OssmSharp.Web.Control;

/// <summary>
/// Owns invitation redemption, saved guest admission, control permission, and host lifecycle cleanup.
/// </summary>
public interface IControlSession : IAdminControlSession, IGuestControlSession
{
    /// <summary>
    /// Expires saved sessions at their fixed deadline and retries required Stop cleanup.
    /// </summary>
    Task ExpireGuestAsync();

    /// <summary>
    /// Disconnects the runtime device during host shutdown.
    /// </summary>
    Task ShutdownAsync();
}
