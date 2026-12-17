using System.Runtime.CompilerServices;
using FastMoq;
using FastMoq.Extensions;
using FastMoq.Providers;
using FastMoq.Providers.MoqProvider;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;
using OssmSharp.Runtime;
using OssmSharp.Runtime.Oem;
using OssmSharp.Web.Control;
using OssmSharp.Web.Guest;
using OssmSharp.Web.Hosting;
using OssmSharp.Web.Models;
using Xunit;

namespace OssmSharp.Web.Tests;

public sealed class GuestCircuitHandlerTests : MockerTestBase<ControlSession>, IAsyncDisposable
{
    private Mock<IOssmDevice>? _device;
    private FakeTimeProvider? _clock;

    protected override Action<Mocker> SetupMocksAction => mocks =>
    {
        _device = DeviceMockSetup.ConnectedDevice(mocks);
        mocks.AddType<Func<string, IOssmDevice>>(_ => _device.Object);
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 4, 15, 12, 0, 0, TimeSpan.Zero));
        mocks.AddType<TimeProvider>(_clock);
        mocks.SetupOptions(new ControlOptions { DeviceIdentifier = "device-1" });
    };

    private Mock<IOssmDevice> Device => _device ?? throw new InvalidOperationException("Device mock was not initialized.");

    [Fact]
    public async Task DisconnectCallbackDetachesBlocksReattachmentUntilDelayedStopCompletesAndRecoversWithoutReplay()
    {
        var logDirectory = Directory.CreateTempSubdirectory("ossm-circuit-");
        var stopStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Device.Setup(device => device.EmergencyStopAsync(It.IsAny<CancellationToken>()))
            .Callback(() => stopStarted.TrySetResult())
            .Returns(stopRelease.Task);

        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(GuestWebApplication).Assembly.GetName().Name,
            });
            builder.Configuration["OSSM:Guest:GuestPort"] = "5119";
            builder.Configuration["OSSM:FileLogging:Directory"] = logDirectory.FullName;
            builder.Logging.ClearProviders();

            await using var app = GuestWebApplication.Build(builder, Component);
            var invitation = (await Component.GetUserStateAsync(TestContext.Current.CancellationToken)).Invitation;
            var redeemed = Component.RedeemInvitation(
                Component.AuthenticateInvitation(invitation.Token),
                new("redeem-1", invitation.Token));
            Assert.True(redeemed.Accepted);
            var sessionId = Component.AuthenticateGuestSession(redeemed.SessionToken);
            Assert.NotNull(sessionId);

            await using var firstScope = app.Services.CreateAsyncScope();
            var firstConnection = firstScope.ServiceProvider.GetRequiredService<IGuestConnectionContext>();
            var handler = Assert.Single(firstScope.ServiceProvider.GetServices<CircuitHandler>().OfType<GuestCircuitHandler>());
            var circuit = (Circuit)RuntimeHelpers.GetUninitializedObject(typeof(Circuit));

            Assert.True(Component.JoinGuest(firstConnection.ConnectionId, sessionId, "join-1").Accepted);
            Assert.True((await Component.AllowGuestAsync("allow-1", TestContext.Current.CancellationToken)).Accepted);
            var sent = await Component.SubmitAsync(
                firstConnection.ConnectionId,
                new("set-1", 0, 40, 50, 60, 70),
                TestContext.Current.CancellationToken);
            Assert.Equal(SettingsResponseStatus.Completed, sent.Status);

            var disconnectTask = handler.OnConnectionDownAsync(circuit, TestContext.Current.CancellationToken);
            await stopStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Controller is detached, Stop is still pending, and reattachment is blocked until Stop settles.
            var whileStopping = Component.GetSavedGuestSession(sessionId);
            Assert.NotNull(whileStopping);
            Assert.False(whileStopping.Connected);
            Assert.False(whileStopping.CanAttach);

            await using var recoveryScope = app.Services.CreateAsyncScope();
            var recoveryConnection = recoveryScope.ServiceProvider.GetRequiredService<IGuestConnectionContext>();
            Assert.NotEqual(firstConnection.ConnectionId, recoveryConnection.ConnectionId);

            var blockedJoin = Component.JoinGuest(recoveryConnection.ConnectionId, sessionId, "join-blocked");
            Assert.False(blockedJoin.Accepted);
            Assert.Equal(ControlResponseCodes.DeviceNotReady, blockedJoin.Code);

            var closedTask = handler.OnCircuitClosedAsync(circuit, TestContext.Current.CancellationToken);
            stopRelease.SetResult();
            await Task.WhenAll(disconnectTask, closedTask);

            // Once Stop settles, recovery can attach and resume without replaying prior settings.
            var afterStop = Component.GetSavedGuestSession(sessionId);
            Assert.NotNull(afterStop);
            Assert.False(afterStop.Connected);
            Assert.True(afterStop.CanAttach);

            var recoveredJoin = Component.JoinGuest(recoveryConnection.ConnectionId, sessionId, "join-2");
            Assert.True(recoveredJoin.Accepted);
            var guestState = await Component.GetGuestStateAsync(
                recoveryConnection.ConnectionId,
                TestContext.Current.CancellationToken);
            Assert.True(guestState.Joined);
            Assert.True(guestState.ControlAllowed);
            Assert.True(guestState.CanResumeAfterStop);

            Mocks.Verify<IOssmDevice>(device => device.EmergencyStopAsync(FastArg.Any<CancellationToken>()), TimesSpec.Once);
            Mocks.Verify<IOssmDevice>(
                device => device.SetAsync(FastArg.Any<MotionSettings>(), FastArg.Any<CancellationToken>()),
                TimesSpec.Once);
        }
        finally
        {
            stopRelease.TrySetResult();
            logDirectory.Delete(recursive: true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Component.DisposeAsync();
        }
        finally
        {
            base.Dispose();
        }
    }
}
