using OssmSharp.Web.Models;

namespace OssmSharp.Web.Control;

/// <summary>
/// Exposes guest-only invitation, session, and motion operations to the Guest web host.
/// </summary>
public interface IGuestControlSession
{
    /// <summary>
    /// Checks an invitation token without redeeming it.
    /// </summary>
    string? AuthenticateInvitation(string? token);

    /// <summary>
    /// Consumes the current invitation once, without attaching a controller or granting control.
    /// </summary>
    GuestRedemptionResponse RedeemInvitation(string? invitationId, GuestJoinRequest request);

    /// <summary>
    /// Validates a saved-session credential against the current invitation and fixed expiry.
    /// </summary>
    string? AuthenticateGuestSession(string? token);

    /// <summary>
    /// Returns nonsensitive saved-session metadata for an authenticated identity, without attaching a controller.
    /// </summary>
    SavedGuestSession? GetSavedGuestSession(string? sessionId);

    /// <summary>
    /// Attaches one controller to the current saved session.
    /// </summary>
    ControlResponse JoinGuest(string connectionId, string? sessionId, string correlation);

    /// <summary>
    /// Returns state visible to the specified guest connection.
    /// </summary>
    Task<GuestSessionState> GetGuestStateAsync(string connectionId, CancellationToken cancellationToken);

    /// <summary>
    /// Renews permission for the admitted guest connection.
    /// </summary>
    Task<ControlResponse> RenewGuestAsync(string connectionId, string correlation);

    /// <summary>
    /// Submits authorised settings to the runtime.
    /// </summary>
    Task<SettingsResponse> SubmitAsync(string connectionId, SettingsRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Requests runtime Stop for the admitted guest.
    /// </summary>
    Task<ControlResponse> StopGuestAsync(string connectionId, string correlation);

    /// <summary>
    /// Retracts once and stops for the permitted guest, discarding pending settings.
    /// </summary>
    Task<ControlResponse> ResetPositionGuestAsync(string connectionId, string correlation, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the admitted guest and requests runtime Stop.
    /// </summary>
    Task<ControlResponse> LeaveGuestAsync(string connectionId, string correlation);

    /// <summary>
    /// Revokes an offline saved session and requests Stop.
    /// </summary>
    Task<ControlResponse> LeaveSavedGuestAsync(string? sessionId, string correlation);

    /// <summary>
    /// Detaches a disconnected controller and requests Stop while preserving saved admission and existing permission.
    /// </summary>
    Task GuestDisconnectedAsync(string connectionId);
}
