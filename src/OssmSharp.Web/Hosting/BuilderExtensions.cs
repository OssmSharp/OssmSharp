using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OssmSharp.Web.Guest;
using OssmSharp.Web.Models;
using Serilog;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Json;

namespace OssmSharp.Web.Hosting;

/// <summary>
/// Configures host builder defaults for logging, telemetry, and health checks.
/// </summary>
public static class HostBuilderExtensions
{
    extension<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        /// <summary>
        /// Registers shared logging, telemetry, and health checks.
        /// </summary>
        /// <returns>The configured host builder.</returns>
        public TBuilder AddServiceDefaults()
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.AddFileLogging();

            var telemetry = builder.Services.AddOpenTelemetry()
                .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation())
                .WithTracing(tracing =>
                {
                    tracing.AddSource("Microsoft.AspNetCore.SignalR.Server")
                        .AddAspNetCoreInstrumentation(options =>
                            options.Filter = context =>
                                !context.Request.Path.StartsWithSegments(HealthEndpointPaths.Readiness)
                                && !context.Request.Path.StartsWithSegments(HealthEndpointPaths.Aliveness));
                });

            if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            {
                telemetry.UseOtlpExporter();
            }

            builder.AddDefaultHealthChecks();
            return builder;
        }

        /// <summary>
        /// Registers structured file logging at Information and higher.
        /// </summary>
        /// <param name="defaultDirectory">The default log directory, or null for <c>logs</c> in the content root.</param>
        /// <returns>The configured host builder.</returns>
        public TBuilder AddFileLogging(string? defaultDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(builder);
            var configuration = builder.Configuration.GetSection("OSSM:FileLogging");
            builder.Services
                .AddOptionsWithValidateOnStart<FileLoggingOptions, FileLoggingOptionsValidator>()
                .Configure(options => options.Directory = defaultDirectory ?? Path.Combine(builder.Environment.ContentRootPath, "logs"))
                .Bind(configuration);
            builder.Logging
                .AddFilter<SerilogLoggerProvider>(null, LogLevel.Information)
                .AddFilter<SerilogLoggerProvider>("Microsoft.AspNetCore", LogLevel.Warning);
            builder.Services.AddSingleton<ILoggerProvider>(CreateFileLogger);
            return builder;
        }

        /// <summary>
        /// Registers readiness and liveness health checks.
        /// </summary>
        /// <returns>The configured host builder.</returns>
        public TBuilder AddDefaultHealthChecks()
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.AddHealthChecks()
                .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);
            return builder;
        }
    }

    private static SerilogLoggerProvider CreateFileLogger(IServiceProvider services)
    {
        var logDirectory = services.GetRequiredService<IOptions<FileLoggingOptions>>().Value.Directory;
        Directory.CreateDirectory(logDirectory);
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.FromLogContext()
            .WriteTo.File(
                new JsonFormatter(),
                Path.Combine(logDirectory, "web-.log"),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 10 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: 7,
                shared: true)
            .CreateLogger();
        return new SerilogLoggerProvider(logger, dispose: true);
    }
}

/// <summary>
/// Maps development readiness and liveness endpoints on a <see cref="WebApplication"/>.
/// </summary>
public static class WebApplicationEndpointExtensions
{
    extension(WebApplication app)
    {
        /// <summary>
        /// Maps readiness and liveness endpoints only in development.
        /// </summary>
        /// <returns>The configured web application.</returns>
        public WebApplication MapDefaultEndpoints()
        {
            ArgumentNullException.ThrowIfNull(app);
            if (app.Environment.IsDevelopment())
            {
                app.MapHealthChecks(HealthEndpointPaths.Readiness);
                app.MapHealthChecks(HealthEndpointPaths.Aliveness, new HealthCheckOptions
                {
                    Predicate = check => check.Tags.Contains("live"),
                });
            }

            return app;
        }

        /// <summary>
        /// Maps static web assets, resolving the endpoints manifest from the content root when bundled there.
        /// </summary>
        /// <returns>The configured web application.</returns>
        public WebApplication MapWebStaticAssets()
        {
            ArgumentNullException.ThrowIfNull(app);
            var manifest = Path.Combine(
                app.Environment.ContentRootPath,
                $"{app.Environment.ApplicationName}.staticwebassets.endpoints.json");
            app.MapStaticAssets(File.Exists(manifest) ? manifest : null);
            return app;
        }
    }
}

/// <summary>
/// Configures loopback and reverse-proxy access policies and security headers.
/// </summary>
public static class AccessPolicyExtensions
{
    extension(IApplicationBuilder app)
    {
        /// <summary>
        /// Rejects non-loopback requests and disallowed origins, and sets response security headers.
        /// </summary>
        /// <param name="port">The port expected in the loopback host and origin.</param>
        public void UseLocalAccessPolicy(int port)
        {
            ArgumentNullException.ThrowIfNull(app);
            UseAccessPolicy(app, port, publicOrigin: null);
        }

        /// <summary>
        /// Allows local access and access through the configured HTTPS reverse proxy.
        /// </summary>
        /// <param name="options">The validated guest port and public URL settings.</param>
        public void UseGuestAccessPolicy(GuestOptions options)
        {
            ArgumentNullException.ThrowIfNull(app);
            ArgumentNullException.ThrowIfNull(options);
            var publicOrigin = options.Hostname.Length == 0 ? null : new Uri(options.Hostname).GetLeftPart(UriPartial.Authority);
            if (publicOrigin is not null)
            {
                var forwarded = new ForwardedHeadersOptions
                {
                    ForwardedHeaders = ForwardedHeaders.XForwardedProto,
                    ForwardLimit = 1,
                };
                forwarded.KnownIPNetworks.Clear();
                forwarded.KnownProxies.Clear();
                forwarded.KnownProxies.Add(IPAddress.Loopback);
                app.UseForwardedHeaders(forwarded);
            }

            UseAccessPolicy(app, options.GuestPort, publicOrigin);
        }
    }

    private static void UseAccessPolicy(IApplicationBuilder app, int port, string? publicOrigin)
    {
        app.UseExceptionHandler();
        var host = $"127.0.0.1:{port}";
        var origin = $"http://{host}";
        var publicHost = publicOrigin is null ? null : new Uri(publicOrigin).Authority;
        var policy = $"default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self' ws://{host}; img-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
        var publicPolicy = publicOrigin is null ? null : policy.Replace($"ws://{host}", $"wss://{publicHost}", StringComparison.Ordinal);
        app.Use(async (context, next) =>
        {
            var local = string.Equals(context.Request.Host.Value, host, StringComparison.OrdinalIgnoreCase);
            var proxied = publicHost is not null
                && string.Equals(context.Request.Host.Value, publicHost, StringComparison.OrdinalIgnoreCase)
                && context.Request.IsHttps;
            if ((!local && !proxied)
                || context.Connection.RemoteIpAddress is not { } address
                || !IPAddress.IsLoopback(address))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            var suppliedOrigin = context.Request.Headers.Origin.ToString();
            var needsOrigin = context.WebSockets.IsWebSocketRequest
                || context.Request.Method is not ("GET" or "HEAD" or "OPTIONS");
            var expectedOrigin = local ? origin : publicOrigin;
            if ((needsOrigin || suppliedOrigin.Length > 0) && !suppliedOrigin.Equals(expectedOrigin, StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Content-Security-Policy"] = local ? policy : publicPolicy;
            await next(context).ConfigureAwait(false);
        });
    }
}

/// <summary>
/// Registers validated Admin, Guest, Kestrel, Blazor, and guest-session services.
/// </summary>
public static class WebServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Registers and validates the loopback-only admin configuration at startup.
        /// </summary>
        /// <returns>The supplied service collection.</returns>
        public IServiceCollection AddAdminConfiguration()
        {
            ArgumentNullException.ThrowIfNull(services);
            services
                .AddOptionsWithValidateOnStart<AdminOptions, AdminOptionsValidator>()
                .BindConfiguration("OSSM:Admin", options => options.ErrorOnUnknownConfiguration = true)
                .Validate<IConfiguration>(
                    (_, configuration) =>
                        !configuration.GetSection("Kestrel").Exists()
                        && !configuration.GetValue<bool>(WebHostDefaults.PreferHostingUrlsKey),
                    "Admin listener overrides are not supported. Use OSSM:Admin:ListenPort for the 127.0.0.1 listener.");
            return services;
        }

        /// <summary>
        /// Registers and validates the guest listener configuration at startup.
        /// </summary>
        /// <returns>The supplied service collection.</returns>
        public IServiceCollection AddGuestConfiguration()
        {
            ArgumentNullException.ThrowIfNull(services);
            services
                .AddOptionsWithValidateOnStart<GuestOptions, GuestOptionsValidator>()
                .BindConfiguration("OSSM:Guest", options => options.ErrorOnUnknownConfiguration = true)
                .Validate<IConfiguration>(
                    (_, configuration) =>
                        !configuration.GetSection("Kestrel").Exists()
                        && !configuration.GetValue<bool>(WebHostDefaults.PreferHostingUrlsKey),
                    "Guest listener overrides are not supported. Use OSSM:Guest:GuestPort for the 127.0.0.1 listener.");
            services.AddOptions<HostFilteringOptions>().Configure<IOptions<GuestOptions>>((filter, options) =>
            {
                filter.AllowedHosts = options.Value.Hostname.Length == 0
                    ? ["127.0.0.1"]
                    : ["127.0.0.1", new Uri(options.Value.Hostname).Host];
            });
            return services;
        }

        /// <summary>
        /// Registers the fixed loopback listener for the unauthenticated admin web host.
        /// </summary>
        /// <returns>The supplied service collection.</returns>
        public IServiceCollection AddAdminListener()
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddOptions<KestrelServerOptions>()
                .Configure<IOptions<AdminOptions>>((server, options) =>
                {
                    server.Listen(IPAddress.Loopback, options.Value.ListenPort);
                    server.Limits.MaxRequestBodySize = 16_384;
                });
            return services;
        }

        /// <summary>
        /// Registers the fixed loopback listener for the guest web host.
        /// </summary>
        /// <returns>The supplied service collection.</returns>
        public IServiceCollection AddGuestListener()
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddOptions<KestrelServerOptions>()
                .Configure<IOptions<GuestOptions>>((server, options) =>
                {
                    server.Listen(IPAddress.Loopback, options.Value.GuestPort);
                    server.Limits.MaxRequestBodySize = 16_384;
                });
            return services;
        }

        /// <summary>
        /// Registers constrained interactive Blazor defaults.
        /// </summary>
        /// <returns>The supplied service collection.</returns>
        public IServiceCollection AddLocalBlazor()
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddProblemDetails();
            services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
            services.TryAddSingleton(TimeProvider.System);
            services.AddDataProtection();
            services.AddRazorComponents().AddInteractiveServerComponents(options =>
            {
                options.DetailedErrors = false;
                options.DisconnectedCircuitRetentionPeriod = TimeSpan.Zero;
                options.JSInteropDefaultCallTimeout = TimeSpan.FromSeconds(2);
            });
            services.ConfigureHttpJsonOptions(options =>
            {
                options.SerializerOptions.PropertyNameCaseInsensitive = false;
                options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
                options.SerializerOptions.AllowDuplicateProperties = false;
                options.SerializerOptions.RespectRequiredConstructorParameters = true;
                options.SerializerOptions.RespectNullableAnnotations = true;
                options.SerializerOptions.MaxDepth = 12;
            });
            return services;
        }

        /// <summary>
        /// Registers fixed-expiry protected browser-session cookies, antiforgery validation, and circuit disconnect cleanup.
        /// </summary>
        /// <returns>The supplied service collection.</returns>
        public IServiceCollection AddGuestSession()
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddDataProtection().SetApplicationName("OssmSharp.GuestWeb");
            services.AddAuthentication(GuestSessionEndpoint.Scheme)
                .AddCookie(GuestSessionEndpoint.Scheme, options =>
                {
                    options.Cookie.Name = GuestSessionEndpoint.CookieName;
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SameSite = SameSiteMode.Strict;
                    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    options.Cookie.Path = "/";
                    options.ExpireTimeSpan = TimeSpan.FromHours(24);
                    options.SlidingExpiration = false;
                    options.Events.OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    };
                    options.Events.OnRedirectToAccessDenied = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    };
                });
            services.AddOptions<CookieAuthenticationOptions>(GuestSessionEndpoint.Scheme)
                .Configure<TimeProvider>((options, time) =>
                {
                    options.TimeProvider = time;
                    options.Events.OnValidatePrincipal = context =>
                    {
                        if (context.Properties.ExpiresUtc is not { } expiry || expiry <= time.GetUtcNow())
                        {
                            context.RejectPrincipal();
                        }

                        return Task.CompletedTask;
                    };
                });
            services.AddAuthorization();
            services.AddCascadingAuthenticationState();
            services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
            services.AddScoped<IGuestConnectionContext, GuestConnectionContext>();
            services.AddScoped<CircuitHandler, GuestCircuitHandler>();
            return services;
        }
    }
}

internal static class HealthEndpointPaths
{
    internal const string Readiness = "/health";
    internal const string Aliveness = "/alive";
}
