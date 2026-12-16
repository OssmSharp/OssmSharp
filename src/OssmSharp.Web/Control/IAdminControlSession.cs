using OssmSharp.Web.Models;

namespace OssmSharp.Web.Control;

/// <summary>
/// Exposes administrator-only control operations to the loopback-only Admin web host.
/// </summary>
public interface IAdminControlSession
{
    /// <summary>
    /// Returns state visible to the user.
    /// </summary>
    Task<UserSessionState> GetUserStateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Re-arms when needed, then allows the admitted guest to submit settings until revoked.
    /// </summary>
    Task<ControlResponse> AllowGuestAsync(string correlation, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes guest permission and requests runtime Stop for the user.
    /// </summary>
    Task<ControlResponse> StopAsync(string correlation);

    /// <summary>
    /// Retracts once and stops for the user without granting guest permission.
    /// </summary>
    Task<ControlResponse> ResetPositionAsync(string correlation, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the current saved guest session before requesting runtime Stop, including when the guest is offline.
    /// </summary>
    Task<ControlResponse> EndGuestAsync(string correlation);

    /// <summary>
    /// Replaces the invitation, immediately revoking the saved session, then requests any required Stop.
    /// </summary>
    Task<ControlResponse> RefreshInvitationAsync(string correlation);

    /// <summary>
    /// Connects the selected device through the runtime.
    /// </summary>
    Task<ControlResponse> ConnectAsync(string correlation, CancellationToken cancellationToken);
}
