using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using OssmSharp.Web.Admin;
using OssmSharp.Web.Control;
using OssmSharp.Web.Models;

namespace OssmSharp.Web.Components.Admin;

/// <summary>
/// Renders the loopback-only user control page.
/// </summary>
public sealed partial class Home
{
    private const string GuestDisconnectConfirmation = "The current guest will be disconnected and will need a new invite. Are you sure?";

    private readonly CancellationTokenSource _lifetime = new();
    private UserNoticeState _notice = new(TimeProvider.System);
    private UserSessionState? _state;
    private IJSObjectReference? _module;
    private Task? _pollingTask;
    private bool _loaded;
    private bool _busy;
    private bool _safetyBusy;
    private bool _connecting;
    private bool _connectionLost;
    private bool _previewStopped;
    private Func<Task>? _pendingGuestAction;
    private long _actionNoticeVersion;

    private DeviceSettingsSnapshot? _stoppedSettings;
    private string _noticeVariant = "success";

    [Inject]
    private IAdminControlSession Control { get; set; } = default!;

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    [Inject]
    private TimeProvider Time { get; set; } = default!;

    [Inject]
    private IOptions<AdminOptions> Options { get; set; } = default!;

    [Inject]
    private ILogger<Home> Logger { get; set; } = default!;

    private bool ConfirmingGuest => _pendingGuestAction is not null;

    private string InvitationText =>
        _state is null
            ? string.Empty
            : $"{Options.Value.GuestHostname.TrimEnd('/')}/join#invite={Uri.EscapeDataString(_state.Invitation.Token)}";

    private string GuestStatus => _state switch
    {
        { GuestJoined: false } => "No guest",
        { GuestConnected: false, GuestControlAllowed: true } => "Guest allowed (offline)",
        { GuestConnected: false } => "Guest offline",
        { GuestControlAllowed: true } => "Guest allowed",
        _ => "Guest joined",
    };

    private string GuestVariant => _state switch
    {
        { GuestControlAllowed: true } => "success",
        { GuestJoined: true } => "warning",
        _ => "neutral",
    };

    private string ConnectionStatus => _connecting ? "Connecting" : _state?.Device switch
    {
        { IsConnecting: true } => "Connecting",
        { IsConnected: true } => "Connected",
        { ConnectionFailed: true } => "Failed",
        null => "Unknown",
        _ => "Disconnected",
    };

    private string ConnectionVariant => ConnectionStatus switch
    {
        "Connected" => "success",
        "Connecting" => "warning",
        "Failed" => "danger",
        _ => "neutral",
    };

    private bool DeviceUnavailable => _connectionLost || _state?.Device is not { IsConnected: true, IsConnecting: false };

    /// <summary>
    /// Cancels and awaits polling before releasing browser resources.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _lifetime.CancelAsync();
            if (_pollingTask is not null)
            {
                await _pollingTask;
            }

            if (_module is not null)
            {
                try
                {
                    await _module.InvokeVoidAsync("disposeConnectionTimer");
                }
                catch (Exception exception) when (exception is JSDisconnectedException or JSException or OperationCanceledException)
                {
                }
                finally
                {
                    try
                    {
                        await _module.DisposeAsync();
                    }
                    catch (Exception exception) when (exception is JSDisconnectedException or JSException or OperationCanceledException)
                    {
                    }
                }
            }
        }
        finally
        {
            _lifetime.Dispose();
        }
    }

    protected override void OnInitialized() => _notice = new(Time);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            if (firstRender)
            {
                _module = await Js.InvokeAsync<IJSObjectReference>("import", _lifetime.Token, "./admin.js");
                _lifetime.Token.ThrowIfCancellationRequested();
                StateHasChanged();
                _pollingTask = PollAsync();
            }

            if (_module is not null)
            {
                await _module.InvokeVoidAsync("updateConnectionTimer", _lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (JSDisconnectedException)
        {
        }
    }

    private static string NewCorrelation() => Guid.NewGuid().ToString("N");

    private async Task PollAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), Time);
            string? renderedMessage = null;
            string? renderedCopyLabel = null;
            do
            {
                var state = await Control.GetUserStateAsync(_lifetime.Token);
                if (_previewStopped && !_busy && !_safetyBusy && state.Device?.TransmittedSettings != _stoppedSettings)
                {
                    _previewStopped = false;
                }

                if (!_loaded || _state != state || renderedMessage != _notice.Message || renderedCopyLabel != _notice.CopyLabel)
                {
                    _state = state;
                    _loaded = true;
                    renderedMessage = _notice.Message;
                    renderedCopyLabel = _notice.CopyLabel;
                    await InvokeAsync(StateHasChanged);
                }
            }
            while (await timer.WaitForNextTickAsync(_lifetime.Token));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            _loaded = true;
            _connectionLost = true;
            _notice.Show("Unable to connect to the user service. Reload the page.", true);
            await InvokeAsync(StateHasChanged);
        }
    }

    private Task AllowGuest() => RunAsync(
        nameof(IAdminControlSession.AllowGuestAsync),
        token => Control.AllowGuestAsync(NewCorrelation(), token),
        null);

    private Task Stop() => RunAsync(
        nameof(IAdminControlSession.StopAsync),
        _ => Control.StopAsync(NewCorrelation()),
        "Stopped.",
        safety: true,
        stopPreview: true,
        pendingMessage: "Stopping ...");

    private Task ResetPosition() => RunAsync(
        nameof(IAdminControlSession.ResetPositionAsync),
        token => Control.ResetPositionAsync(NewCorrelation(), token),
        "Position reset. Stopped.",
        stopPreview: true,
        pendingMessage: "Resetting position ...");

    private Task EndGuest() => RunGuestActionAsync(
        nameof(IAdminControlSession.EndGuestAsync),
        _ => Control.EndGuestAsync(NewCorrelation()),
        "Guest session ended.",
        "Ending guest session ...",
        confirm: true);

    private Task RefreshInvitation() => RunGuestActionAsync(
        nameof(IAdminControlSession.RefreshInvitationAsync),
        _ => Control.RefreshInvitationAsync(NewCorrelation()),
        "Invitation refreshed. The previous guest session ended.",
        "Refreshing invitation ...",
        confirm: _state?.GuestConnected == true);

    private Task Connect() => RunAsync(
        nameof(IAdminControlSession.ConnectAsync),
        token => Control.ConnectAsync(NewCorrelation(), token),
        null,
        confirmConnection: true);

    private Task RunGuestActionAsync(
        string action,
        Func<CancellationToken, Task<ControlResponse>> command,
        string message,
        string pendingMessage,
        bool confirm)
    {
        if (ConfirmingGuest || _safetyBusy || _connectionLost)
        {
            return Task.CompletedTask;
        }

        if (!confirm)
        {
            return RunAsync(action, command, message, safety: true, stopPreview: true, pendingMessage: pendingMessage);
        }

        _pendingGuestAction = () => RunAsync(action, command, message, safety: true, stopPreview: true, pendingMessage: pendingMessage);
        return Task.CompletedTask;
    }

    private Task ConfirmGuest()
    {
        if (_pendingGuestAction is not { } command || _safetyBusy || _connectionLost)
        {
            return Task.CompletedTask;
        }

        _pendingGuestAction = null;
        return command();
    }

    private void CancelGuest() => _pendingGuestAction = null;

    private async Task Copy()
    {
        if (_module is null || _state is null || _state.InvitationConsumed)
        {
            return;
        }

        try
        {
            _notice.CopyCompleted(await _module.InvokeAsync<bool>("copy", _lifetime.Token, InvitationText));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
            _notice.CopyCompleted(false);
        }
    }

    private async Task RunAsync(
        string action,
        Func<CancellationToken, Task<ControlResponse>> command,
        string? message,
        bool safety = false,
        bool confirmConnection = false,
        bool stopPreview = false,
        string? pendingMessage = null)
    {
        if (_safetyBusy || (!safety && _busy))
        {
            return;
        }

        var noticeVersion = ++_actionNoticeVersion;
        var accepted = false;
        var previousInvitation = safety ? _state?.Invitation.Token : null;
        if (safety)
        {
            _safetyBusy = true;
        }
        else
        {
            _busy = true;
            _connecting = confirmConnection;
        }

        _noticeVariant = stopPreview ? "warning" : "info";
        if (stopPreview)
        {
            _previewStopped = true;
            _stoppedSettings = _state?.Device?.TransmittedSettings;
            _notice.Show(pendingMessage ?? message);
            await InvokeAsync(StateHasChanged);
        }

        try
        {
            var response = await command(_lifetime.Token);
            if (!response.Accepted)
            {
                if (noticeVersion != _actionNoticeVersion)
                {
                    Logger.SupersededActionCompleted(action, "rejected");
                    return;
                }

                await ShowActionRejectedAsync(action, response.Code, previousInvitation);
                return;
            }

            accepted = true;
            if (!safety || !_busy)
            {
                _state = await Control.GetUserStateAsync(_lifetime.Token);
            }

            if (noticeVersion != _actionNoticeVersion)
            {
                Logger.SupersededActionCompleted(action, "accepted");
                return;
            }

            if (stopPreview)
            {
                _stoppedSettings = _state?.Device?.TransmittedSettings;
            }

            if (confirmConnection && _state?.Device?.IsConnected != true)
            {
                _notice.Show("Device connection is not confirmed. Check the connection state.", true);
            }
            else
            {
                _noticeVariant = "success";
                _notice.Show(message);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            ShowActionFailure(action, message, accepted, noticeVersion);
        }
        finally
        {
            if (safety)
            {
                _safetyBusy = false;
            }
            else
            {
                _busy = false;
                _connecting = false;
            }

            await InvokeAsync(StateHasChanged);
        }
    }

    private void ShowActionFailure(string action, string? message, bool accepted, long noticeVersion)
    {
        if (noticeVersion != _actionNoticeVersion)
        {
            Logger.SupersededActionCompleted(action, accepted ? "accepted-state-unavailable" : "unknown");
            return;
        }

        if (accepted)
        {
            Logger.SessionStateRefreshFailed(action);
            var failureMessage = message is null
                ? "The action completed, but the latest state is unavailable. Reload the page."
                : $"{message} The latest state is unavailable. Reload the page.";
            _notice.Show(failureMessage, true);
            return;
        }

        _notice.Show("The action outcome is unknown. Check the latest state before trying again.", true);
    }

    private async Task ShowActionRejectedAsync(string action, string code, string? previousInvitation)
    {
        _notice.Show($"The action was rejected ({code}).", true);
        if (previousInvitation is null)
        {
            return;
        }

        try
        {
            _state = await Control.GetUserStateAsync(_lifetime.Token);
            if (_state.Invitation.Token != previousInvitation)
            {
                _notice.Show($"Guest session ended. Stop was not confirmed ({code}). Use Stop again.", true);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            Logger.SessionStateRefreshFailed(action);
            _notice.Show($"The action was rejected ({code}). The latest session state is unavailable.", true);
        }
    }
}
