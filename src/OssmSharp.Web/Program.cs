using OssmSharp.Runtime.Oem;
using OssmSharp.Web.Control;
using OssmSharp.Web.Hosting;
using OssmSharp.Web.Models;

namespace OssmSharp.Web;

internal static class Program
{
    // Native Bluetooth callbacks must not depend on a console application's macOS main thread.
    private static Task<int> Main(string[] args) => Task.Run(async () =>
    {
        if (ApplicationVersion.TryWrite(args, Console.Out))
        {
            return 0;
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath =
#if MACOS
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources")),
#else
                AppContext.BaseDirectory,
#endif
        });

        string? defaultLogDirectory = null;
        if (builder.Configuration["OSSM:FileLogging:Directory"] is null)
        {
#if MACOS
            var launchDirectory = ObjCRuntime.Runtime.OriginalWorkingDirectory;
            if (string.IsNullOrEmpty(launchDirectory))
            {
                throw new InvalidOperationException(
                    "The launch folder is unknown. Configure OSSM:FileLogging:Directory.");
            }
#else
            var launchDirectory = Environment.CurrentDirectory;
#endif
            defaultLogDirectory = Path.Combine(launchDirectory, "logs");
        }

        builder.AddFileLogging(defaultLogDirectory);
        builder.Services
            .AddOptionsWithValidateOnStart<WebOptions, WebOptionsValidator>()
            .BindConfiguration("OSSM:Web");
        builder.Services
            .AddOptionsWithValidateOnStart<ControlOptions, ControlOptionsValidator>()
            .BindConfiguration("OSSM:Control");
        builder.Services
            .AddOptionsWithValidateOnStart<GuestOptions, GuestOptionsValidator>()
            .BindConfiguration("OSSM:Guest");

#if MACOS
        using var bluetoothQueue = new CoreFoundation.DispatchQueue("OssmSharp.Web.Bluetooth");
        Shiny.BleServiceCollectionExtensions.AddBluetoothLE(
            builder.Services,
            new Shiny.BluetoothLE.AppleBleConfiguration(DispatchQueue: bluetoothQueue));
#endif
        builder.Services.AddOssmSharpOemRuntime();
        builder.Services.AddSingleton<IControlSession, ControlSession>();
        builder.Services.AddSingleton<IAdminControlSession>(provider => provider.GetRequiredService<IControlSession>());
        builder.Services.AddSingleton<IGuestControlSession>(provider => provider.GetRequiredService<IControlSession>());
        builder.Services.AddHostedService<DeviceLeaseManagementService>();
        builder.Services.AddSingleton<IWebApplicationFactory, WebApplicationFactory>();
        builder.Services.AddHostedService<WebApplications>();

        using var host = builder.Build();
        var applications = host.Services.GetServices<IHostedService>().OfType<WebApplications>().Single();
        await host.RunAsync().ConfigureAwait(false);
        return applications.ExecuteTask?.IsFaulted == true ? 1 : 0;
    });
}
