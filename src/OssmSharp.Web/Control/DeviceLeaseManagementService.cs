using Microsoft.Extensions.Options;
using OssmSharp.Web.Models;

namespace OssmSharp.Web.Control;

internal sealed class DeviceLeaseManagementService(
    IControlSession session,
    IOptions<ControlOptions> options,
    TimeProvider timeProvider,
    ILogger<DeviceLeaseManagementService> logger) : BackgroundService
{
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        await session.ShutdownAsync().ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromMilliseconds(options.Value.GuestControlCheckMilliseconds),
            timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await session.ExpireGuestAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
            {
                logger.RequiredStopRetryFailed(exception);
            }
        }
    }
}
