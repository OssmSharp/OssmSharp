using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using OssmSharp.Web.Control;
using OssmSharp.Web.Models;

namespace OssmSharp.Web.Guest;

internal static class GuestSessionEndpoints
{
    extension(WebApplication app)
    {
        internal void MapGuestSession()
        {
            ArgumentNullException.ThrowIfNull(app);
            app.MapGet("/guest-session", GuestSessionEndpoint.BootstrapAsync);
            app.MapPost("/guest-session/redeem", GuestSessionEndpoint.RedeemAsync);
            app.MapPost("/guest-session/leave", GuestSessionEndpoint.LeaveAsync);
            app.MapPost("/guest-session/clear", GuestSessionEndpoint.ClearAsync);
        }
    }
}

internal sealed class GuestSessionEndpoint
{
    internal const string Scheme = "GuestBrowser";
    internal const string CredentialClaim = "ossm:guest-session";
    internal const string CookieName = "ossm-guest-session";

    internal static async Task<IResult> BootstrapAsync(
        HttpContext context,
        IGuestControlSession session,
        IAntiforgery antiforgery,
        ILogger<GuestSessionEndpoint> logger)
    {
        var credential = context.User.FindFirstValue(GuestSessionEndpoint.CredentialClaim);
        if (credential is null)
        {
            if (context.Request.Cookies.ContainsKey(GuestSessionEndpoint.CookieName))
            {
                await context.SignOutAsync(GuestSessionEndpoint.Scheme);
            }

            return Results.Ok(new { code = "no-session", requestToken = antiforgery.GetAndStoreTokens(context).RequestToken });
        }

        var sessionId = session.AuthenticateGuestSession(credential);
        var saved = sessionId is null ? null : session.GetSavedGuestSession(sessionId);
        if (saved is null)
        {
            await context.SignOutAsync(GuestSessionEndpoint.Scheme);
            context.User = new ClaimsPrincipal(new ClaimsIdentity());
            logger.SessionRequestRejected("bootstrap", ControlResponseCodes.InvalidGuestSession);
            return ProblemWithCode(
                StatusCodes.Status401Unauthorized,
                "Invalid guest session.",
                ControlResponseCodes.InvalidGuestSession,
                requestToken: antiforgery.GetAndStoreTokens(context).RequestToken);
        }

        return Results.Ok(new
        {
            code = "ready",
            requestToken = antiforgery.GetAndStoreTokens(context).RequestToken,
            connected = saved.Connected,
            canAttach = saved.CanAttach,
            expiresAt = saved.ExpiresAt,
        });
    }

    internal static async Task<IResult> RedeemAsync(
        HttpContext context,
        GuestInvitation invitation,
        IGuestControlSession session,
        IAntiforgery antiforgery,
        ILogger<GuestSessionEndpoint> logger,
        TimeProvider time)
    {
        if (!await ValidateAntiforgeryAsync(context, antiforgery, logger))
        {
            return ProblemWithCode(StatusCodes.Status400BadRequest, "Invalid request.", "invalid-request");
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            logger.SessionRequestRejected("redeem", "session-exists");
            return ProblemWithCode(StatusCodes.Status409Conflict, "A guest session already exists.", "session-exists");
        }

        if (invitation.Token is not { Length: > 0 and <= 128 }
            || invitation.Token.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
        {
            logger.SessionRequestRejected("redeem", ControlResponseCodes.InvalidInvitation);
            return ProblemWithCode(StatusCodes.Status400BadRequest, "Invalid invitation.", ControlResponseCodes.InvalidInvitation);
        }

        var invitationId = session.AuthenticateInvitation(invitation.Token);
        var redeemed = session.RedeemInvitation(invitationId, new(Guid.NewGuid().ToString("N"), invitation.Token));
        if (!redeemed.Accepted)
        {
            logger.SessionRequestRejected("redeem", redeemed.Code);
            return ProblemWithCode(StatusCodes.Status409Conflict, "Invitation redemption rejected.", redeemed.Code);
        }

        if (redeemed.SessionToken is null || redeemed.ExpiresAt is not { } expiry || expiry <= time.GetUtcNow())
        {
            logger.SessionResponseInvalid("redeem");
            return ProblemWithCode(StatusCodes.Status502BadGateway, "Invalid saved-session lifetime.", "invalid-response");
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, redeemed.Correlation), new Claim(GuestSessionEndpoint.CredentialClaim, redeemed.SessionToken)],
            GuestSessionEndpoint.Scheme));
        await context.SignInAsync(
            GuestSessionEndpoint.Scheme,
            principal,
            new()
            {
                IsPersistent = true,
                AllowRefresh = false,
                IssuedUtc = expiry.AddHours(-24),
                ExpiresUtc = expiry,
            });
        logger.BrowserSessionSaved();
        return Results.Ok(new { code = "saved" });
    }

    internal static async Task<IResult> LeaveAsync(
        HttpContext context,
        IGuestControlSession session,
        IAntiforgery antiforgery,
        ILogger<GuestSessionEndpoint> logger)
    {
        if (!await ValidateAntiforgeryAsync(context, antiforgery, logger))
        {
            return ProblemWithCode(StatusCodes.Status400BadRequest, "Invalid request.", "invalid-request", accepted: false);
        }

        var credential = context.User.FindFirstValue(GuestSessionEndpoint.CredentialClaim);
        if (credential is null)
        {
            logger.SessionRequestRejected("leave", "no-session");
            return ProblemWithCode(StatusCodes.Status400BadRequest, "No active guest session.", "no-session", accepted: false);
        }

        var retainCookie = false;
        try
        {
            var sessionId = session.AuthenticateGuestSession(credential);
            var result = await session.LeaveSavedGuestAsync(sessionId, Guid.NewGuid().ToString("N"));
            if (result.Accepted)
            {
                logger.BrowserSessionEnded();
                return Results.Ok(new { accepted = true, code = result.Code });
            }

            if (result.Code == ControlResponseCodes.GuestAlreadyJoined)
            {
                retainCookie = true;
            }

            logger.SessionRequestRejected("leave", result.Code);
            return ProblemWithCode(StatusCodes.Status409Conflict, "Guest leave rejected.", result.Code, accepted: false);
        }
        finally
        {
            if (!retainCookie)
            {
                await context.SignOutAsync(GuestSessionEndpoint.Scheme);
            }
        }
    }

    internal static async Task<IResult> ClearAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        ILogger<GuestSessionEndpoint> logger)
    {
        if (!await ValidateAntiforgeryAsync(context, antiforgery, logger))
        {
            return ProblemWithCode(StatusCodes.Status400BadRequest, "Invalid request.", "invalid-request");
        }

        await context.SignOutAsync(GuestSessionEndpoint.Scheme);
        logger.BrowserCookieCleared();
        return Results.Ok(new { code = "cookie-cleared" });
    }

    private static async Task<bool> ValidateAntiforgeryAsync(HttpContext context, IAntiforgery antiforgery, ILogger logger)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            logger.SessionRequestRejected("antiforgery", "invalid-request");
            return false;
        }
    }

    private static IResult ProblemWithCode(
        int statusCode,
        string title,
        string code,
        string? requestToken = null,
        bool? accepted = null)
    {
        Dictionary<string, object?> extensions = [with(StringComparer.Ordinal)];
        extensions["code"] = code;
        if (requestToken is not null)
        {
            extensions["requestToken"] = requestToken;
        }

        if (accepted is { } value)
        {
            extensions["accepted"] = value;
        }

        return Results.Problem(title: title, statusCode: statusCode, extensions: extensions);
    }
}
