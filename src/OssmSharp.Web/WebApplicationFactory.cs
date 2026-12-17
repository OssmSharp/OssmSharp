using System.Globalization;
using Microsoft.Extensions.Options;
using OssmSharp.Web.Control;
using OssmSharp.Web.Hosting;
using OssmSharp.Web.Models;

namespace OssmSharp.Web;

/// <summary>
/// Builds isolated Guest and Admin application containers sharing one in-process control session.
/// </summary>
public sealed class WebApplicationFactory(
    IConfiguration configuration,
    IHostEnvironment environment,
    IOptions<WebOptions> webOptions,
    IOptions<GuestOptions> guestOptions,
    IOptions<FileLoggingOptions> fileLogging,
    IAdminControlSession adminSession,
    IGuestControlSession guestSession) : IWebApplicationFactory
{
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    private readonly IHostEnvironment _environment = environment ?? throw new ArgumentNullException(nameof(environment));
    private readonly IOptions<WebOptions> _webOptions = webOptions ?? throw new ArgumentNullException(nameof(webOptions));
    private readonly IOptions<GuestOptions> _guestOptions = guestOptions ?? throw new ArgumentNullException(nameof(guestOptions));
    private readonly IOptions<FileLoggingOptions> _fileLogging = fileLogging ?? throw new ArgumentNullException(nameof(fileLogging));
    private readonly IAdminControlSession _adminSession = adminSession ?? throw new ArgumentNullException(nameof(adminSession));
    private readonly IGuestControlSession _guestSession = guestSession ?? throw new ArgumentNullException(nameof(guestSession));

    /// <inheritdoc />
    public IHost Create(int index)
    {
        var roleName = index switch
        {
            0 => "OssmSharp.Web.Guest",
            1 => "OssmSharp.Web.Admin",
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        if (_configuration["OSSM:Admin:ListenPort"] is not null
            || _configuration["OSSM:Guest:GuestPort"] is not null)
        {
            throw new InvalidOperationException(
                "Configure listener ports under OSSM:Web:AdminPort and OSSM:Web:GuestPort, not OSSM:Admin:ListenPort or OSSM:Guest:GuestPort.");
        }

        var assemblyName = typeof(WebApplicationFactory).Assembly.GetName().Name ?? "OssmSharp.Web";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = assemblyName,
            EnvironmentName = _environment.EnvironmentName,
            ContentRootPath = _environment.ContentRootPath,
            WebRootPath = Path.Combine(_environment.ContentRootPath, "wwwroot"),
        });
        builder.Configuration.AddConfiguration(_configuration);

        var settings = _webOptions.Value;
        var guestHostname = _guestOptions.Value.Hostname;
        var resolvedGuestHostname = string.IsNullOrEmpty(guestHostname)
            ? $"http://127.0.0.1:{settings.GuestPort}"
            : guestHostname;
        builder.Configuration.AddInMemoryCollection(
            [
                new("OSSM:Admin:ListenPort", settings.AdminPort.ToString(CultureInfo.InvariantCulture)),
                new("OSSM:Admin:GuestHostname", resolvedGuestHostname),
                new("OSSM:Guest:GuestPort", settings.GuestPort.ToString(CultureInfo.InvariantCulture)),
                new("OSSM:FileLogging:Directory", Path.Combine(_fileLogging.Value.Directory, roleName)),
            ]);

        // Only the outer host owns console signals; each listener still has its own lifetime.
        builder.Services.AddSingleton<IHostLifetime, ApplicationHostLifetime>();
        return index == 0
            ? GuestWebApplication.Build(builder, _guestSession)
            : AdminWebApplication.Build(builder, _adminSession);
    }
}
