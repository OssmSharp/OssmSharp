namespace OssmSharp.Web.Models;

/// <summary>
/// Identifies the caller-visible result of a settings request.
/// </summary>
public enum SettingsResponseStatus
{
    /// <summary>
    /// The runtime completed all settings writes.
    /// </summary>
    Completed,

    /// <summary>
    /// The runtime superseded the request with a newer request.
    /// </summary>
    Superseded,

    /// <summary>
    /// The runtime cancelled the request.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The session rejected the request before invoking the runtime.
    /// </summary>
    Rejected,

    /// <summary>
    /// The runtime failed while processing the request.
    /// </summary>
    Failed,
}

/// <summary>
/// Reports whether a UI control request was accepted.
/// </summary>
/// <param name="Correlation">The caller-provided request identifier.</param>
/// <param name="Code">The stable result code.</param>
/// <param name="Accepted">Whether the request was accepted.</param>
public sealed record ControlResponse(string Correlation, string Code, bool Accepted);

/// <summary>
/// Describes the last complete requested selection successfully sent by the owning session, not observed motion.
/// </summary>
/// <param name="Pattern">The requested pattern, if available.</param>
/// <param name="Speed">The requested speed (as an integer percentage) in [0, 100], not rounded raw velocity; null if no successful selection is available.</param>
/// <param name="Stroke">The requested stroke percentage, if available.</param>
/// <param name="Depth">The requested depth percentage, if available.</param>
/// <param name="Sensation">The requested sensation percentage, if available.</param>
public sealed record DeviceSettingsSnapshot(int? Pattern, int? Speed, int? Stroke, int? Depth, int? Sensation);

/// <summary>
/// Projects the runtime's last known device controls.
/// </summary>
/// <param name="Pattern">The observed runtime pattern value, if available.</param>
/// <param name="Speed">The speed calculated by the runtime from velocity and stroke in the same device snapshot. Preserves decimals and values above 100%; null when unavailable or device stroke is zero.</param>
/// <param name="Stroke">The observed stroke percentage, if available.</param>
/// <param name="Depth">The observed depth percentage, if available.</param>
/// <param name="Sensation">The observed sensation percentage, if available.</param>
/// <param name="IsArmed">Whether the runtime accepts settings.</param>
/// <param name="ConnectionFailed">Whether the runtime recorded a connection failure.</param>
/// <param name="IsConnected">Whether connection setup completed and the connection remains open.</param>
/// <param name="IsConnecting">Whether the session is selecting or connecting a device.</param>
/// <param name="Name">The selected device name when disclosed to the user.</param>
/// <param name="Identifier">The selected device identifier when disclosed to the user.</param>
/// <param name="ConnectedAt">When the current successful connection completed, if known.</param>
/// <param name="TransmittedSettings">The last successfully sent requested selection disclosed to the user.</param>
/// <param name="IsResettingPosition">Whether a one-shot position reset is still running or cleaning up.</param>
public sealed record DeviceStateSnapshot(
    int? Pattern,
    double? Speed,
    int? Stroke,
    int? Depth,
    int? Sensation,
    bool IsArmed,
    bool ConnectionFailed,
    bool IsConnected = false,
    bool IsConnecting = false,
    string? Name = null,
    string? Identifier = null,
    DateTimeOffset? ConnectedAt = null,
    DeviceSettingsSnapshot? TransmittedSettings = null,
    bool IsResettingPosition = false);

/// <summary>
/// Contains the private invitation token shown only to the user.
/// </summary>
/// <param name="Token">The token a guest presents to join.</param>
public sealed record GuestInvitation(string Token);

/// <summary>
/// Requests admission as the current guest.
/// </summary>
/// <param name="Correlation">The caller-provided request identifier.</param>
/// <param name="InvitationToken">The private token supplied by the user.</param>
public sealed record GuestJoinRequest(string Correlation, string InvitationToken);

/// <summary>
/// Describes single-use invitation redemption without attaching a controller or granting motion permission.
/// </summary>
/// <param name="Correlation">The request identifier.</param>
/// <param name="Code">The accepted or rejected result code.</param>
/// <param name="Accepted">Whether the invitation was consumed.</param>
/// <param name="SessionToken">The private saved-session credential, present only on acceptance.</param>
/// <param name="ExpiresAt">The fixed expiry, 24 hours after redemption, present only on acceptance.</param>
public sealed record GuestRedemptionResponse(
    string Correlation,
    string Code,
    bool Accepted,
    string? SessionToken = null,
    DateTimeOffset? ExpiresAt = null);

/// <summary>
/// Describes UI session state that may be disclosed to the guest.
/// </summary>
/// <param name="Joined">Whether this connection is the current guest.</param>
/// <param name="ControlAllowed">Whether the user currently permits settings requests.</param>
/// <param name="ControlExpiresAt">Reserved for compatibility; permission no longer expires.</param>
/// <param name="Device">The runtime's last known device state, if available.</param>
/// <param name="CanResumeAfterStop">Whether a deliberate request may re-arm after guest Stop or transport-loss Stop.</param>
public sealed record GuestSessionState(
    bool Joined,
    bool ControlAllowed,
    DateTimeOffset? ControlExpiresAt,
    DeviceStateSnapshot? Device,
    bool CanResumeAfterStop = false)
{
    /// <summary>
    /// Gets the saved session's absolute expiry for the attached guest, or null when unavailable.
    /// </summary>
    public DateTimeOffset? SessionExpiresAt { get; init; }
}

/// <summary>
/// Describes a validated saved guest session without exposing its credential or device state.
/// </summary>
/// <param name="Connected">Whether a controller is currently attached.</param>
/// <param name="ExpiresAt">The absolute session expiry; activity never extends it.</param>
/// <param name="CanAttach">Whether the controller slot is free and required Stop/reset cleanup has settled.</param>
public sealed record SavedGuestSession(bool Connected, DateTimeOffset ExpiresAt, bool CanAttach);

/// <summary>
/// Contains one complete settings request from a UI.
/// </summary>
/// <param name="Correlation">The caller-provided request identifier.</param>
/// <param name="Pattern">The runtime pattern value.</param>
/// <param name="Speed">The requested speed (as an integer percentage) in [0, 100], using 50 for 50%.</param>
/// <param name="Stroke">The requested stroke percentage in [0, 100].</param>
/// <param name="Depth">The requested depth percentage.</param>
/// <param name="Sensation">The requested sensation percentage.</param>
/// <remarks>
/// The runtime alone converts speed to firmware velocity, rounding down to a whole percentage.
/// Zero speed or stroke, or a converted velocity below 1%, sends zero velocity.
/// Depth and sensation do not affect conversion. Speed is not physical speed or strokes per minute.
/// </remarks>
public sealed record SettingsRequest(
    string Correlation,
    int Pattern,
    int Speed,
    int Stroke,
    int Depth,
    int Sensation);

/// <summary>
/// Reports the runtime result of one settings request.
/// </summary>
/// <param name="Correlation">The caller-provided request identifier.</param>
/// <param name="Status">The runtime result or rejection category.</param>
/// <param name="CommandsWritten">The number of primitive settings writes completed by the runtime.</param>
/// <param name="ErrorCode">A safe error code when the request failed or was rejected.</param>
public sealed record SettingsResponse(
    string Correlation,
    SettingsResponseStatus Status,
    int CommandsWritten,
    string? ErrorCode = null);

/// <summary>
/// Describes invitation, guest permission, and device state visible to the user.
/// </summary>
/// <param name="Invitation">The invitation offered to a guest.</param>
/// <param name="GuestJoined">Whether a guest is currently admitted.</param>
/// <param name="GuestControlAllowed">Whether the user currently permits guest settings requests.</param>
/// <param name="ControlExpiresAt">Reserved for compatibility; guest permission no longer expires.</param>
/// <param name="Device">The runtime's last known device state, if available.</param>
public sealed record UserSessionState(
    GuestInvitation Invitation,
    bool GuestJoined,
    bool GuestControlAllowed,
    DateTimeOffset? ControlExpiresAt,
    DeviceStateSnapshot? Device)
{
    /// <summary>
    /// Gets whether the admitted guest currently has an attached controller.
    /// </summary>
    public bool GuestConnected { get; init; }

    /// <summary>
    /// Gets the absolute saved-session expiry, or null when no guest is admitted.
    /// </summary>
    public DateTimeOffset? GuestSessionExpiresAt { get; init; }

    /// <summary>
    /// Gets whether the current invitation has already been redeemed.
    /// </summary>
    public bool InvitationConsumed { get; init; }
}

/// <summary>
/// Represents an operation result returned to guest browser code.
/// </summary>
/// <param name="Ok">Whether the control session accepted the command.</param>
/// <param name="Code">The accepted or rejected operation code.</param>
public sealed record BrowserReply(bool Ok, string Code);

/// <summary>
/// Contains complete guest settings for display or settings requests.
/// </summary>
/// <remarks>
/// Selected, sent, and submitted values express speed as an integer percentage in [0, 100], using 50 for 50%.
/// Only the runtime converts them to firmware velocity.
/// </remarks>
public sealed record BrowserSettings(int Pattern, int Speed, int Stroke, int Depth, int Sensation);

/// <summary>
/// Represents browser-selected guest values and feedback for display, not motion authorisation.
/// </summary>
/// <param name="Selected">The guest's selected settings, with speed as an integer percentage.</param>
/// <param name="Sent">The last completed selection, cleared by failed or interrupted requests.</param>
/// <param name="Status">The browser-side status text.</param>
/// <param name="Error">The browser-side error text, if any.</param>
/// <param name="PreviewStopped">Whether Stop, reset, or unavailable control pauses the illustration.</param>
/// <param name="ErrorVariant">The semantic style for feedback: danger, warning, or info.</param>
/// <param name="CanSend">Whether the browser has a changed selection available for manual sending.</param>
/// <param name="SentNoticeVersion">Identifies a completed send so its feedback fade restarts only for a new result.</param>
public sealed record GuestDisplayState(
    BrowserSettings Selected,
    BrowserSettings? Sent,
    string Status,
    string? Error,
    bool PreviewStopped = false,
    string ErrorVariant = "danger",
    bool CanSend = false,
    long SentNoticeVersion = 0);
