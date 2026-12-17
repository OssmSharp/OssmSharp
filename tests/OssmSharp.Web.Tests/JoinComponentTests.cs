using System.Security.Claims;
using FastMoq;
using FastMoq.Extensions;
using FastMoq.Providers;
using FastMoq.Providers.MoqProvider;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using Moq;
using OssmSharp.Web.Components.Guest;
using OssmSharp.Web.Control;
using OssmSharp.Web.Guest;
using OssmSharp.Web.Models;
using Xunit;

namespace OssmSharp.Web.Tests;

public sealed class JoinComponentTests : MockerTestBase<Join>, IAsyncDisposable
{
    private const string ConnectionId = "conn-1";
    private const string SessionId = "session-1";
    private Mock<IGuestControlSession> _client = null!;
    private RecordingJsModule _module = null!;
    private FakeTimeProvider _time = null!;
    private StateOnlyRenderer _renderer = null!;

    protected override Action<Mocker> SetupMocksAction => mocks =>
    {
        _client = mocks.GetOrCreateMock<IGuestControlSession>().AsMoq();
        _module = new();
        _time = new();
        mocks.AddType<TimeProvider>(_time);
        mocks.GetOrCreateMock<IGuestConnectionContext>().AsMoq()
            .SetupGet(context => context.ConnectionId).Returns(ConnectionId);
        mocks.GetOrCreateMock<AuthenticationStateProvider>().AsMoq()
            .Setup(provider => provider.GetAuthenticationStateAsync())
            .ReturnsAsync(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(GuestSessionEndpoint.CredentialClaim, "saved-credential")], GuestSessionEndpoint.Scheme))));
        mocks.GetOrCreateMock<IJSRuntime>().AsMoq()
            .Setup(js => js.InvokeAsync<IJSObjectReference>("import", It.IsAny<CancellationToken>(), It.IsAny<object?[]>()))
            .Returns(new ValueTask<IJSObjectReference>(_module));
        _client.Setup(client => client.AuthenticateGuestSession("saved-credential")).Returns(SessionId);
        _client.Setup(client => client.GuestDisconnectedAsync(ConnectionId)).Returns(Task.CompletedTask);
    };

    protected override Action<Join> CreatedComponentAction => component =>
    {
        ComponentTestAccess.Inject(component, "Session", Mocks.GetRequiredObject<IGuestControlSession>());
        ComponentTestAccess.Inject(component, "Connection", Mocks.GetRequiredObject<IGuestConnectionContext>());
        ComponentTestAccess.Inject(component, "Time", _time);
        ComponentTestAccess.Inject(component, "JavaScript", Mocks.GetRequiredObject<IJSRuntime>());
        ComponentTestAccess.Inject(component, "Logger", NullLogger<Join>.Instance);
        ComponentTestAccess.Inject(component, "Authentication", Mocks.GetRequiredObject<AuthenticationStateProvider>());
        _renderer = new(component);
    };

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _renderer.DisposeAsync();
            await _module.DisposeAsync();
        }
        finally { base.Dispose(); }
    }

    [Fact]
    public async Task ReadyRequiresPermissionAndAUsableDevice()
    {
        Assert.False(Read<bool>("Ready"));
        Assert.Equal(new BrowserReply(false, "not-ready"), await Component.SubmitSettings(new(0, 50, 10, 20, 75)));
        var usable = Device();
        foreach (var (device, allowed, resume, expected) in new (DeviceStateSnapshot?, bool, bool, bool)[]
        {
            (null, true, false, false), (null, true, true, false),
            (usable with { IsConnected = false }, true, false, false),
            (usable with { IsConnecting = true }, true, false, false),
            (usable with { IsArmed = false }, true, false, false),
            (usable with { ConnectionFailed = true }, true, false, false),
            (usable with { IsArmed = false, ConnectionFailed = true }, true, true, false),
            (usable, false, false, false), (usable, true, false, true),
            (usable with { IsArmed = false }, true, true, true),
        })
        {
            SetState(new(true, allowed, null, device, resume));
            Assert.Equal(expected, Read<bool>("Ready"));
            if (!expected)
                Assert.Equal(new BrowserReply(false, "not-ready"), await Component.SubmitSettings(new(0, 50, 10, 20, 75)));
        }
        Mocks.Verify<IGuestControlSession>(client => client.SubmitAsync(FastArg.Any<string>(), FastArg.Any<SettingsRequest>(), FastArg.Any<CancellationToken>()), TimesSpec.NeverCalled);
        Mocks.Verify<IGuestControlSession>(client => client.RenewGuestAsync(FastArg.Any<string>(), FastArg.Any<string>()), TimesSpec.NeverCalled);
        foreach (var field in new[] { "_leaving", "_connectionLost", "_disposed" })
        {
            ComponentTestAccess.Set(Component, field, true);
            Assert.False(Read<bool>("Ready"));
            ComponentTestAccess.Set(Component, field, false);
        }
        ComponentTestAccess.Set(Component, "_joined", false);
        Assert.False(Read<bool>("Ready"));
        SetState(new(false, true, null, usable));
        Assert.False(Read<bool>("Ready"));
    }

    [Fact]
    public async Task SubmitSettingsRejectsUnsupportedOrInvalidValuesBeforeRpc()
    {
        SetState(new(true, true, null, Device()));
        var valid = new BrowserSettings(0, 50, 10, 20, 75);
        foreach (var settings in new[]
        {
            valid with { Pattern = 7 }, valid with { Speed = -1 }, valid with { Speed = 101 },
            valid with { Sensation = -1 }, valid with { Sensation = 101 },
            valid with { Depth = -1 }, valid with { Depth = 101 },
            valid with { Stroke = -1 }, valid with { Stroke = 101 }, valid with { Stroke = 21 },
        })
            Assert.Equal(new BrowserReply(false, "invalid-input"), await Component.SubmitSettings(settings));
        Mocks.Verify<IGuestControlSession>(client => client.SubmitAsync(FastArg.Any<string>(), FastArg.Any<SettingsRequest>(), FastArg.Any<CancellationToken>()), TimesSpec.NeverCalled);
        var requests = new List<SettingsRequest>();
        _client.Setup(client => client.SubmitAsync(ConnectionId, It.IsAny<SettingsRequest>(), It.IsAny<CancellationToken>()))
            .Returns((string _, SettingsRequest request, CancellationToken _) =>
            {
                requests.Add(request);
                return Task.FromResult(new SettingsResponse(request.Correlation, SettingsResponseStatus.Completed, 5));
            });
        for (var pattern = 0; pattern <= 6; pattern++)
        {
            var settings = new BrowserSettings(pattern, pattern == 0 ? 0 : 100, 100, 100, pattern == 0 ? 0 : 100);
            Assert.Equal(new BrowserReply(true, "Completed"), await Component.SubmitSettings(settings));
            var request = requests[^1];
            Assert.Equal(
                (settings.Pattern, settings.Speed, settings.Stroke, settings.Depth, settings.Sensation),
                (request.Pattern, request.Speed, request.Stroke, request.Depth, request.Sensation));
            Assert.True(Guid.TryParseExact(request.Correlation, "N", out _));
        }
        Assert.Equal(7, requests.Count);
        Assert.Equal(7, requests.Select(request => request.Correlation).Distinct().Count());
        Assert.Equal(new BrowserReply(true, "Completed"), await Component.SubmitSettings(new(0, 0, 0, 0, 0)));
        var zero = requests[^1];
        Assert.Equal((0, 0, 0, 0, 0), (zero.Pattern, zero.Speed, zero.Stroke, zero.Depth, zero.Sensation));
        Assert.Equal(8, requests.Count);
        _client.Setup(client => client.SubmitAsync(ConnectionId, It.IsAny<SettingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsResponse("rejected", SettingsResponseStatus.Rejected, 0, "invalid-settings"));
        Assert.Equal(new BrowserReply(false, "invalid-settings"), await Component.SubmitSettings(valid));
        _client.Setup(client => client.SubmitAsync(ConnectionId, It.IsAny<SettingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsResponse("rejected", SettingsResponseStatus.Rejected, 0, "control-not-allowed"));
        Assert.Equal(new BrowserReply(false, "control-not-allowed"), await Component.SubmitSettings(valid));
        _client.Setup(client => client.SubmitAsync(ConnectionId, It.IsAny<SettingsRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, SettingsRequest _, CancellationToken token) =>
            {
                await Read<CancellationTokenSource>("_lifetime").CancelAsync();
                token.ThrowIfCancellationRequested();
                return new SettingsResponse("unused", SettingsResponseStatus.Completed, 5);
            });
        Assert.Equal(new BrowserReply(false, "outcome-unknown"), await Component.SubmitSettings(valid));
    }

    [Theory]
    [InlineData("invalid-guest-session", false)]
    [InlineData("device-not-ready", true)]
    public async Task InitializationDistinguishesInvalidSessionAndRecoverableLoss(string code, bool lost)
    {
        _client.Setup(client => client.JoinGuest(ConnectionId, SessionId, It.IsAny<string>()))
            .Returns(new ControlResponse("join", code, false));

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "OnAfterRenderAsync", true));

        Assert.True(Read<bool>("_initialized"));
        Assert.False(Read<bool>("_joined"));
        Assert.False(Read<bool>("_everJoined"));
        Assert.False(Read<bool>("_joining"));
        Assert.Equal(lost, Read<bool>("_connectionLost"));
        Assert.Equal(lost ? 1 : 0, _module.Calls.Count(call => call.Method == "disconnect"));
        Mocks.Verify<IGuestControlSession>(client => client.JoinGuest(ConnectionId, SessionId, FastArg.Any<string>()), TimesSpec.Once);
        Mocks.Verify<IGuestControlSession>(client => client.GetGuestStateAsync(FastArg.Any<string>(), FastArg.Any<CancellationToken>()), TimesSpec.NeverCalled);
        AssertNoMotion();
    }

    [Fact]
    public async Task InitializationRejectionCannotCreateAnAutomaticReloadLoop()
    {
        _client.Setup(client => client.JoinGuest(ConnectionId, SessionId, It.IsAny<string>()))
            .Returns(new ControlResponse("join", "request-failed", false));

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "OnAfterRenderAsync", true));

        Assert.True(Read<bool>("_initialized"));
        Assert.False(Read<bool>("_joined"));
        Assert.False(Read<bool>("_connectionLost"));
        Assert.Equal("initialization-failed", Read<string>("_sessionCode"));
        Assert.Single(_module.Calls, call => call.Method == "endSession");
        Assert.DoesNotContain(_module.Calls, call => call.Method == "disconnect");
        AssertNoMotion();
    }

    [Fact]
    public async Task BrowserImportFailureRendersATerminalErrorWithoutAttachingControl()
    {
        Mocks.GetOrCreateMock<IJSRuntime>().AsMoq()
            .Setup(js => js.InvokeAsync<IJSObjectReference>("import", It.IsAny<CancellationToken>(), It.IsAny<object?[]>()))
            .Throws(new JSException("Import failed"));

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "OnAfterRenderAsync", true));

        Assert.True(Read<bool>("_initialized"));
        Assert.False(Read<bool>("_joined"));
        Assert.False(Read<bool>("_connectionLost"));
        Assert.Equal("initialization-failed", Read<string>("_sessionCode"));
        Assert.Contains("could not start", Read<string>("EndedMessage"));
        Mocks.Verify<IGuestControlSession>(client => client.JoinGuest(FastArg.Any<string>(), FastArg.Any<string?>(), FastArg.Any<string>()), TimesSpec.NeverCalled);
        AssertNoMotion();
    }

    [Fact]
    public async Task InitializationUsesSavedServerPrincipalWithoutExposingCredentialToBrowser()
    {
        _client.Setup(client => client.JoinGuest(ConnectionId, SessionId, It.IsAny<string>()))
            .Returns(new ControlResponse("join", "joined", true));
        _client.Setup(client => client.GetGuestStateAsync(ConnectionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GuestSessionState(true, true, null, Device()));

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "OnAfterRenderAsync", true));

        Assert.True(Read<bool>("_joined"));
        var display = Read<GuestDisplayState>("_display");
        Assert.Equal(0, display.Selected.Speed);
        Assert.Null(display.Sent);
        Assert.True(display.PreviewStopped);
        Assert.DoesNotContain(_module.Calls, call => call.Method == "takeInvitation");
        Assert.DoesNotContain(_module.Calls.SelectMany(call => call.Arguments), value => Equals(value, "saved-credential"));
        Mocks.Verify<IGuestControlSession>(client => client.RedeemInvitation(FastArg.Any<string?>(), FastArg.Any<GuestJoinRequest>()), TimesSpec.NeverCalled);
        AssertNoMotion();
    }

    [Fact]
    public async Task MissingSavedPrincipalCannotStartControl()
    {
        Mocks.GetOrCreateMock<AuthenticationStateProvider>().AsMoq()
            .Setup(provider => provider.GetAuthenticationStateAsync())
            .ReturnsAsync(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
        _module.SessionCode = "no-session";

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "OnAfterRenderAsync", true));

        Assert.True(Read<bool>("_initialized"));
        Assert.False(Read<bool>("_joined"));
        Mocks.Verify<IGuestControlSession>(client => client.JoinGuest(FastArg.Any<string>(), FastArg.Any<string?>(), FastArg.Any<string>()), TimesSpec.NeverCalled);
        AssertNoMotion();
    }

    [Fact]
    public async Task SecondTabWaitsWithoutStoppingTheConnectedTab()
    {
        _client.Setup(client => client.JoinGuest(ConnectionId, SessionId, It.IsAny<string>()))
            .Returns(new ControlResponse("join", ControlResponseCodes.GuestAlreadyJoined, false));

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "OnAfterRenderAsync", true));

        Assert.True(Read<bool>("_connectionLost"));
        Assert.False(Read<bool>("_joined"));
        var disconnected = Assert.Single(_module.Calls, call => call.Method == "disconnect");
        Assert.Equal("session-in-use", Assert.Single(disconnected.Arguments));
        Mocks.Verify<IGuestControlSession>(client => client.StopGuestAsync(FastArg.Any<string>(), FastArg.Any<string>()), TimesSpec.NeverCalled);
        Mocks.Verify<IGuestControlSession>(client => client.GetGuestStateAsync(FastArg.Any<string>(), FastArg.Any<CancellationToken>()), TimesSpec.NeverCalled);
        AssertNoMotion();
    }

    [Theory]
    [InlineData("ended")]
    [InlineData("faulted")]
    public async Task PollingDistinguishesEndedAndRecoverableLoss(string code)
    {
        var last = new GuestSessionState(true, true, null, Device());
        SetState(last);
        ComponentTestAccess.Set(Component, "_everJoined", true);
        ComponentTestAccess.Set(Component, "_attached", true);
        ComponentTestAccess.Set(Component, "_module", _module);
        ComponentTestAccess.Set(Component, "_display", new GuestDisplayState(new(6, 35, 10, 20, 75), new(6, 35, 10, 20, 75), "sent", null));
        if (code == "ended")
        {
            _client.Setup(client => client.GetGuestStateAsync(ConnectionId, It.IsAny<CancellationToken>())).ReturnsAsync(last with { Joined = false });
        }
        else
        {
            _client.Setup(client => client.GetGuestStateAsync(ConnectionId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Transient state failure"));
        }

        Task poll = Task.CompletedTask;
        await _renderer.RunAsync(() =>
        {
            poll = ComponentTestAccess.InvokeTask(Component, "PollAsync");
            return Task.CompletedTask;
        });
        Mocks.Verify<IGuestControlSession>(client => client.GetGuestStateAsync(FastArg.Any<string>(), FastArg.Any<CancellationToken>()), TimesSpec.NeverCalled);
        _time.Advance(TimeSpan.FromSeconds(1));
        await poll.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(Read<bool>("_joined"));
        Assert.True(Read<bool>("_everJoined"));
        var recoverable = code == "faulted";
        Assert.Equal(recoverable, Read<bool>("_connectionLost"));
        Assert.False(Read<bool>("Ready"));
        if (code == "ended")
        {
            Assert.False(Read<GuestSessionState>("_status").Joined);
            Assert.DoesNotContain(_module.Calls, call => call.Method == "disconnect");
            Assert.Single(_module.Calls, call => call.Method == "endSession");
            Assert.Contains(_module.Calls, call => call.Method == "updateState");
        }
        else
        {
            Assert.Same(last, Read<GuestSessionState>("_status"));
            Assert.Single(_module.Calls, call => call.Method == "disconnect");
            var display = Read<GuestDisplayState>("_display");
            Assert.Equal(new BrowserSettings(6, 0, 10, 20, 75), display.Selected);
            Assert.Null(display.Sent);
        }

        AssertNoMotion();
    }

    [Theory]
    [InlineData(12.5, 20)]
    [InlineData(33.333333333333336, 30)]
    [InlineData(null, 0)]
    [InlineData(50.0, null)]
    [InlineData(400.0, 10)]
    public async Task DisplayPreservesCurrentSpeedAndRecoveryState(double? speed, int? stroke)
    {
        SetState(new(true, true, null, Device() with { Speed = speed, Stroke = stroke, IsResettingPosition = true }, true));
        ComponentTestAccess.Set(Component, "_attached", true);
        ComponentTestAccess.Set(Component, "_module", _module);
        var display = new GuestDisplayState(new(6, 35, 1, 20, 75), null, "Choose settings, then Send.", null, true);
        await _renderer.RunAsync(() => Component.UpdateDisplay(display));
        await ComponentTestAccess.InvokeTask(Component, "PushStateAsync");
        var pushed = Assert.Single(_module.Calls, call => call.Method == "updateState").Arguments[0]!;
        var current = ComponentTestAccess.Get<object>(pushed, "current");
        Assert.Equal(speed, Read<double?>("DeviceSpeed"));
        Assert.Equal(speed, ComponentTestAccess.Get<double?>(current, "speed"));
        Assert.Equal(stroke, ComponentTestAccess.Get<int?>(current, "stroke"));
        Assert.Equal(50, ComponentTestAccess.Get<int?>(current, "sensation"));
        Assert.True(ComponentTestAccess.Get<bool>(pushed, "stopped"));
        Assert.True(ComponentTestAccess.Get<bool>(pushed, "resettingPosition"));
        Assert.True(ComponentTestAccess.Get<bool>(pushed, "ready"));
        Assert.Same(display, Read<GuestDisplayState>("_display"));
        AssertNoMotion();
    }

    [Fact]
    public void GuestPreviewHidesHeadingAndUsesSelectedPatternWithoutDimensionsOrLeaveUi()
    {
        SetState(new(true, true, null, Device()));
        ComponentTestAccess.Set(Component, "_display", new GuestDisplayState(new(4, 57, 10, 20, 75), null, string.Empty, null));
        var preview = Assert.Single(ComponentTestAccess.Parameters(Component, "PatternPreview"));
        Assert.False((bool)preview["ShowHeading"]!);
        Assert.Equal((4, 57.0, 10, 20, 75), ((int?)preview["Pattern"], (double?)preview["Speed"], (int?)preview["Stroke"], (int?)preview["Depth"], (int?)preview["Sensation"]));
        Assert.False(preview.ContainsKey("RailLength"));
        Assert.False(preview.ContainsKey("AttachmentLength"));
        Assert.DoesNotContain("Leave session", ComponentTestAccess.Buttons(Component).Keys);
        AssertNoMotion();
    }

    [Fact]
    public async Task BrowserCallUsesLifetimeCancellationWithoutFailingDisposal()
    {
        ComponentTestAccess.Set(Component, "_module", _module);
        _module.BeforeInvoke = async token =>
        {
            Assert.Equal(Read<CancellationTokenSource>("_lifetime").Token, token);
            await Read<CancellationTokenSource>("_lifetime").CancelAsync();
            token.ThrowIfCancellationRequested();
        };
        await ComponentTestAccess.InvokeTask(Component, "BrowserCallAsync", "updateState", Array.Empty<object?>());
        Assert.False(Read<bool>("_connectionLost"));
        _module.BeforeInvoke = null;
        AssertNoMotion();
    }

    [Fact]
    public async Task UnexpectedBrowserFailureClosesControlAndDiscardsLateDisplay()
    {
        SetState(new(true, true, null, Device()));
        ComponentTestAccess.Set(Component, "_module", _module);
        var selection = new BrowserSettings(6, 35, 10, 20, 75);
        var previousDisplay = new GuestDisplayState(selection, selection, "Settings sent.", null, CanSend: true);
        ComponentTestAccess.Set(Component, "_display", previousDisplay);
        _module.BeforeInvoke = _ => Task.FromException(new JSException("Browser call failed."));
        try
        {
            await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "BrowserCallAsync", "updateState", Array.Empty<object?>()));
            Assert.True(Read<bool>("_connectionLost"));
            Mocks.Verify<IGuestControlSession>(client => client.GuestDisconnectedAsync(ConnectionId), TimesSpec.Once);
            Assert.True(Read<CancellationTokenSource>("_lifetime").IsCancellationRequested);
            Assert.False(Read<bool>("_joined"));
            Assert.False(Read<bool>("Ready"));
            Assert.Null(Read<GuestSessionState?>("_status"));
            var display = Read<GuestDisplayState>("_display");
            Assert.Equal(0, display.Selected.Speed);
            Assert.Null(display.Sent);
            Assert.True(display.PreviewStopped);
            Assert.False(display.CanSend);
            await _renderer.RunAsync(() => Component.UpdateDisplay(previousDisplay));
            Assert.Same(display, Read<GuestDisplayState>("_display"));
            Assert.Equal(new BrowserReply(false, "not-ready"), await Component.SubmitSettings(selection));
            AssertNoMotion();
        }
        finally
        {
            _module.BeforeInvoke = null;
        }
    }

    [Fact]
    public async Task LeavingDisarmsBrowserBeforeWaitingForService()
    {
        SetState(new(true, true, null, Device()));
        ComponentTestAccess.Set(Component, "_attached", true);
        ComponentTestAccess.Set(Component, "_module", _module);
        var completed = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Setup(client => client.LeaveGuestAsync(ConnectionId, It.IsAny<string>())).Returns(completed.Task);
        Task leaving = Task.CompletedTask;
        await _renderer.RunAsync(() =>
        {
            leaving = ComponentTestAccess.InvokeTask(Component, "LeaveAsync");
            return Task.CompletedTask;
        });
        try
        {
            var pushed = Assert.Single(_module.Calls, call => call.Method == "updateState").Arguments[0]!;
            Assert.False(ComponentTestAccess.Get<bool>(pushed, "ready"));
            Assert.False(Read<bool>("Ready"));
            Assert.False(leaving.IsCompleted);
            Assert.DoesNotContain(_module.Calls, call => call.Method == "completeLeave");
            Assert.Equal(new BrowserReply(false, "not-ready"), await Component.SubmitSettings(new(0, 50, 10, 20, 75)));
            AssertNoMotion();
        }
        finally
        {
            completed.TrySetResult(new("leave", "stopped", true));
            await leaving;
        }
        Assert.False(Read<bool>("_joined"));
        Assert.Single(_module.Calls, call => call.Method == "completeLeave");
        Mocks.Verify<IGuestControlSession>(client => client.LeaveGuestAsync(ConnectionId, FastArg.Any<string>()), TimesSpec.Once);
        Mocks.Verify<IGuestControlSession>(client => client.LeaveSavedGuestAsync(FastArg.Any<string?>(), FastArg.Any<string>()), TimesSpec.NeverCalled);
    }

    [Theory]
    [InlineData("device-io-failed")]
    [InlineData("guest-not-joined")]
    public async Task ConnectedLeaveFailureClearsBrowserWithoutClaimingSuccess(string code)
    {
        SetState(new(true, true, null, Device()));
        ComponentTestAccess.Set(Component, "_module", _module);
        _client.Setup(client => client.LeaveGuestAsync(ConnectionId, It.IsAny<string>()))
            .ReturnsAsync(new ControlResponse("leave", code, false));

        await _renderer.RunAsync(() => ComponentTestAccess.InvokeTask(Component, "LeaveAsync"));

        var cleared = Assert.Single(_module.Calls, call => call.Method == "completeLeave");
        Assert.Equal(new BrowserReply(false, code), Assert.Single(cleared.Arguments));
        Assert.Equal("leave-failed", Read<string>("_sessionCode"));
        Assert.False(Read<bool>("_joined"));
        Mocks.Verify<IGuestControlSession>(client => client.LeaveGuestAsync(ConnectionId, FastArg.Any<string>()), TimesSpec.Once);
        AssertNoMotion();
    }

    [Fact]
    public async Task ResetAndStopPreserveResultCodes()
    {
        SetState(new(true, true, null, Device()));
        _client.Setup(client => client.ResetPositionGuestAsync(ConnectionId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ControlResponse("reset", "position-reset", true));
        _client.Setup(client => client.StopGuestAsync(ConnectionId, It.IsAny<string>()))
            .ReturnsAsync(new ControlResponse("stop", "stopped", true));
        Assert.Equal(new BrowserReply(true, "position-reset"), await Component.ResetPosition());
        SetState(new(true, false, null, Device()));
        Assert.Equal(new BrowserReply(false, "not-ready"), await Component.ResetPosition());
        Assert.Equal(new BrowserReply(true, "stopped"), await Component.StopRun());
        Mocks.Verify<IGuestControlSession>(client => client.ResetPositionGuestAsync(ConnectionId, FastArg.Any<string>(), FastArg.Any<CancellationToken>()), TimesSpec.Once);
        Mocks.Verify<IGuestControlSession>(client => client.StopGuestAsync(ConnectionId, FastArg.Any<string>()), TimesSpec.Once);
        AssertNoMotion();
    }

    [Theory]
    [InlineData("same-session", true)]
    [InlineData("replacement-session", false)]
    [InlineData("signed-out", false)]
    [InlineData("faulted", false)]
    public async Task AuthenticationStateChangedOnlyRetainsAdmittedSession(string scenario, bool expectedJoined)
    {
        SetState(new(true, true, null, Device()));
        ComponentTestAccess.Set(Component, "_module", _module);
        ComponentTestAccess.Set(Component, "_admittedSessionId", SessionId);
        _client.Setup(client => client.AuthenticateGuestSession("other-credential")).Returns("session-2");

        Task<AuthenticationState> notification = scenario switch
        {
            "same-session" => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(GuestSessionEndpoint.CredentialClaim, "saved-credential")], GuestSessionEndpoint.Scheme)))),
            "replacement-session" => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(GuestSessionEndpoint.CredentialClaim, "other-credential")], GuestSessionEndpoint.Scheme)))),
            "signed-out" => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))),
            _ => Task.FromException<AuthenticationState>(new InvalidOperationException("auth failed")),
        };

        ComponentTestAccess.Invoke(Component, "OnAuthenticationStateChanged", notification);
        await Read<Task>("_authenticationStateChangeTask");

        Assert.Equal(expectedJoined, Read<bool>("_joined"));
        if (expectedJoined)
        {
            Assert.DoesNotContain(_module.Calls, call => call.Method == "endSession");
        }
        else
        {
            var ended = Assert.Single(_module.Calls, call => call.Method == "endSession");
            Assert.Equal("session-ended", Assert.Single(ended.Arguments));
            Mocks.Verify<IGuestControlSession>(client => client.GuestDisconnectedAsync(ConnectionId), TimesSpec.Once);
        }
    }

    [Fact]
    public async Task SendFailureLogsPartialResultWithoutLeakingCredential()
    {
        var logger = Mocks.GetOrCreateMock<ILogger<Join>>().AsMoq();
        logger.Setup(value => value.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        ComponentTestAccess.Inject(Component, "Logger", logger.Object);
        SetState(new(true, true, null, Device()));
        var settings = new BrowserSettings(0, 50, 10, 20, 75);
        _client.Setup(client => client.SubmitAsync(ConnectionId, It.IsAny<SettingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsResponse("set", SettingsResponseStatus.Failed, 2, "device-not-ready"));

        Assert.Equal(new BrowserReply(false, "device-not-ready"), await Component.SubmitSettings(settings));

        var result = Assert.Single(
            logger.Invocations,
            invocation => invocation.Method.Name == nameof(ILogger.Log) && ((EventId)invocation.Arguments[1]).Id == 9);
        Assert.Equal(LogLevel.Warning, result.Arguments[0]);
        var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(result.Arguments[2]).ToDictionary();
        Assert.Equal("Failed", fields["Status"]);
        Assert.Equal("device-not-ready", fields["Code"]);
        Assert.Equal(2, fields["CommandsWritten"]);
        Assert.DoesNotContain("saved-credential", string.Join(' ', fields.Values));
    }

    [Fact]
    public async Task DisposeAsyncDoesNotHangOnUnresolvedAuthenticationStateChanged()
    {
        SetState(new(true, true, null, Device()));
        ComponentTestAccess.Set(Component, "_module", _module);
        ComponentTestAccess.Set(Component, "_admittedSessionId", SessionId);
        var unresolved = new TaskCompletionSource<AuthenticationState>(TaskCreationOptions.RunContinuationsAsynchronously);

        ComponentTestAccess.Invoke(Component, "OnAuthenticationStateChanged", unresolved.Task);
        await Component.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Mocks.Verify<IGuestControlSession>(client => client.GuestDisconnectedAsync(ConnectionId), TimesSpec.Once);
    }

    private static DeviceStateSnapshot Device() => new(0, 50, 10, 20, 50, true, false, true);

    private T Read<T>(string name) => ComponentTestAccess.Get<T>(Component, name);

    private void SetState(GuestSessionState state)
    {
        ComponentTestAccess.Set(Component, "_joined", state.Joined);
        ComponentTestAccess.Set(Component, "_status", state);
    }

    private void AssertNoMotion()
    {
        Mocks.Verify<IGuestControlSession>(client => client.SubmitAsync(FastArg.Any<string>(), FastArg.Any<SettingsRequest>(), FastArg.Any<CancellationToken>()), TimesSpec.NeverCalled);
        Mocks.Verify<IGuestControlSession>(client => client.RenewGuestAsync(FastArg.Any<string>(), FastArg.Any<string>()), TimesSpec.NeverCalled);
    }
}
