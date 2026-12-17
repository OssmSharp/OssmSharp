using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using OssmSharp.Web.Components.Guest;
using OssmSharp.Web.Control;
using OssmSharp.Web.Guest;
using OssmSharp.Web.Models;

namespace OssmSharp.Web.Hosting;

/// <summary>
/// Builds the isolated guest web application with guest-only session access.
/// </summary>
public static class GuestWebApplication
{
    /// <summary>
    /// Builds the guest application with cookie authentication, guest session endpoints, and guest-only routes.
    /// </summary>
    /// <param name="builder">The configured application builder.</param>
    /// <param name="control">The shared in-process session exposed through its guest interface.</param>
    /// <returns>The application, which the caller must stop and dispose.</returns>
    public static WebApplication Build(WebApplicationBuilder builder, IGuestControlSession control)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(control);

        builder.AddServiceDefaults();
        builder.Services
            .AddGuestConfiguration()
            .AddLocalBlazor()
            .AddGuestSession()
            .AddGuestListener()
            .AddSingleton(control);
        builder.WebHost.UseStaticWebAssets();

        var app = builder.Build();
        try
        {
            app.UseWebSockets();
            app.UseGuestAccessPolicy(app.Services.GetRequiredService<IOptions<GuestOptions>>().Value);
            app.UseStaticFiles();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseAntiforgery();
            app.MapGuestSession();
            app.MapWebStaticAssets();
            app.MapDefaultEndpoints();
            app.MapRazorComponents<GuestApp>().AddInteractiveServerRenderMode(
                options => options.ContentSecurityFrameAncestorsPolicy = "'none'");
            app.MapGet("/", () => new RazorComponentResult<GuestApp>(new { Page = "home" }));
            app.MapGet("/join", () => new RazorComponentResult<GuestApp>(new { Page = "join" }));
            app.MapGet("/not-found", () => new RazorComponentResult<GuestApp>(new { Page = "not-found" }));
            app.MapFallback(() => new RazorComponentResult<GuestApp>(new { Page = "not-found" })
            {
                StatusCode = StatusCodes.Status404NotFound,
            });
            return app;
        }
        catch
        {
            ((IDisposable)app).Dispose();
            throw;
        }
    }
}
