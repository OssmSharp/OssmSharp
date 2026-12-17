using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using OssmSharp.Web.Components.Admin;
using OssmSharp.Web.Control;
using OssmSharp.Web.Models;

namespace OssmSharp.Web.Hosting;

/// <summary>
/// Builds the isolated loopback-only user web application with admin-only session access.
/// </summary>
public static class AdminWebApplication
{
    /// <summary>
    /// Builds the user application with its loopback listener, security headers, and admin-only route.
    /// </summary>
    /// <param name="builder">The configured application builder.</param>
    /// <param name="control">The shared in-process session exposed through its admin interface.</param>
    /// <returns>The application, which the caller must stop and dispose.</returns>
    public static WebApplication Build(WebApplicationBuilder builder, IAdminControlSession control)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(control);

        builder.AddServiceDefaults();
        builder.Services
            .AddAdminConfiguration()
            .AddLocalBlazor()
            .AddAdminListener()
            .AddSingleton(control);
        builder.WebHost.UseStaticWebAssets();

        var app = builder.Build();
        try
        {
            app.UseWebSockets();
            app.UseLocalAccessPolicy(app.Services.GetRequiredService<IOptions<AdminOptions>>().Value.ListenPort);
            app.UseStaticFiles();
            app.UseAntiforgery();
            app.MapWebStaticAssets();
            app.MapDefaultEndpoints();
            app.MapRazorComponents<AdminApp>().AddInteractiveServerRenderMode(
                options => options.ContentSecurityFrameAncestorsPolicy = "'none'");
            app.MapGet("/", () => new RazorComponentResult<AdminApp>());
            return app;
        }
        catch
        {
            ((IDisposable)app).Dispose();
            throw;
        }
    }
}
