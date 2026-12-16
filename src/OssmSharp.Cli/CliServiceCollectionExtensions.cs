using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OssmSharp.Runtime;
using OssmSharp.Runtime.Oem;

namespace OssmSharp.Cli;

internal static class CliServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddCliCommands(TextWriter output, TextWriter error)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(error);

            services.AddLogging();
            services.AddKeyedSingleton("output", output);
            services.AddKeyedSingleton("error", error);
            services.TryAddSingleton(provider => PromptConsole.FromConsole(
                provider.GetRequiredKeyedService<TextWriter>("output"),
                provider.GetRequiredKeyedService<TextWriter>("error")));
            services.TryAddSingleton<IPromptInput>(_ => PrettyPromptInput.Create(error));
            services.TryAddSingleton<IPromptInterruptState, PromptInterruptState>();
            services.TryAddSingleton<Func<IOssmDevice, IPromptHandler>>(provider => device => new PromptHandler(
                device,
                provider.GetRequiredService<IPromptInput>(),
                provider.GetRequiredKeyedService<TextWriter>("output"),
                provider.GetRequiredKeyedService<TextWriter>("error"),
                provider.GetRequiredService<PromptConsole>(),
                provider.GetRequiredService<IPromptInterruptState>()));

            services.AddTransient<ListCommand>();
            services.AddTransient(provider => new PromptCommand(
                provider.GetRequiredService<IDeviceDiscovery>(),
                provider.GetRequiredService<Func<string, IOssmDevice>>(),
                provider.GetRequiredService<Func<IOssmDevice, IPromptHandler>>(),
                provider.GetRequiredKeyedService<TextWriter>("error"),
                provider.GetRequiredService<ILogger<PromptCommand>>()));

            return services;
        }
    }
}
