using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FastMoq;
using FastMoq.Extensions;
using FastMoq.Providers;
using FastMoq.Providers.MoqProvider;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using OssmSharp.Web.Control;
using OssmSharp.Web.Guest;
using OssmSharp.Web.Hosting;
using OssmSharp.Web.Models;
using Xunit;

namespace OssmSharp.Web.Tests;

public sealed class GuestSessionEndpointTests : IAsyncDisposable
{
    private const string Invitation = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string InvitationId = "invite-id-1";
    private const string Credential = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
    private const string SessionId = "session-id-1";
    private const string LocalOrigin = "http://127.0.0.1:5001";
    private readonly Mocker _mocks = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly CookieContainer _cookies = new();
    private WebApplication? _app;
    private Mock<IGuestControlSession>? _session;

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_app is not null)
            {
                await _app.DisposeAsync();
            }
        }
        finally
        {
            _mocks.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task RedemptionSetsProtectedHostOnlyHttpOnlyCookieWithFixedExpiry(bool publicOrigin)
    {
        using var http = await StartAsync(publicOrigin);
        var state = await BootstrapAsync(http);
        using var request = Mutation("/guest-session/redeem", state.GetProperty("requestToken").GetString()!, publicOrigin);
        request.Content = JsonContent.Create(new GuestInvitation(Invitation));

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var header = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(GuestSessionEndpoint.CookieName, StringComparison.Ordinal));
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Wed, 02 Jan 2030 00:00:00 GMT", header, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", header, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(publicOrigin, header.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Credential, header, StringComparison.Ordinal);
        Assert.DoesNotContain(Credential, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        if (!publicOrigin)
        {
            var cookie = _cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]!;
            var options = _app!.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(GuestSessionEndpoint.Scheme);
            var ticket = options.TicketDataFormat.Unprotect(cookie.Value)!;
            Assert.Equal(Credential, ticket.Principal.FindFirstValue(GuestSessionEndpoint.CredentialClaim));
            Assert.Equal(_clock.GetUtcNow(), ticket.Properties.IssuedUtc);
            Assert.Equal(_clock.GetUtcNow().AddHours(24), ticket.Properties.ExpiresUtc);
            Assert.True(ticket.Properties.IsPersistent);
            Assert.False(ticket.Properties.AllowRefresh);
        }

        _mocks.Verify<IGuestControlSession>(
            session => session.JoinGuest(FastArg.Any<string>(), FastArg.Any<string?>(), FastArg.Any<string>()),
            TimesSpec.NeverCalled);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CookieSurvivesNewClientWithoutExtendingLifetimeAndExpiresAtTheBoundary()
    {
        using var first = await StartAsync();
        await RedeemAsync(first);
        using var returning = CreateClient();
        _clock.Advance(TimeSpan.FromHours(12));

        var state = await BootstrapAsync(returning);

        Assert.Equal("ready", state.GetProperty("code").GetString());
        Assert.Equal(new DateTimeOffset(2030, 1, 2, 0, 0, 0, TimeSpan.Zero), state.GetProperty("expiresAt").GetDateTimeOffset());
        _clock.Advance(TimeSpan.FromHours(12));
        state = await BootstrapAsync(returning);
        Assert.Equal("no-session", state.GetProperty("code").GetString());
        Assert.Null(_cookies.GetCookies(returning.BaseAddress!)[GuestSessionEndpoint.CookieName]);
        _mocks.Verify<IGuestControlSession>(session => session.GetSavedGuestSession(SessionId), TimesSpec.Once);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RevokedCookieReturnsProblemDetailsIsClearedAndFreshInvitationCanBeRedeemed()
    {
        using var http = await StartAsync();
        await RedeemAsync(http);
        _session!.Setup(session => session.GetSavedGuestSession(SessionId)).Returns((SavedGuestSession?)null);

        using var bootstrapResponse = await http.GetAsync("/guest-session", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, bootstrapResponse.StatusCode);
        Assert.Equal("application/problem+json", bootstrapResponse.Content.Headers.ContentType?.MediaType);
        var state = await bootstrapResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        Assert.Equal(ControlResponseCodes.InvalidGuestSession, state.GetProperty("code").GetString());
        Assert.Equal(401, state.GetProperty("status").GetInt32());
        Assert.Null(_cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]);
        using var request = Mutation("/guest-session/redeem", state.GetProperty("requestToken").GetString()!);
        request.Content = JsonContent.Create(new GuestInvitation(Invitation));
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _mocks.Verify<IGuestControlSession>(
            session => session.RedeemInvitation(InvitationId, FastArg.Any<GuestJoinRequest>()),
            TimesSpec.Exactly(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task MissingAntiforgeryOrWrongOriginCannotConsumeAnInvitation(bool wrongOrigin)
    {
        using var http = await StartAsync();
        var state = await BootstrapAsync(http);
        using var request = Mutation("/guest-session/redeem", wrongOrigin ? state.GetProperty("requestToken").GetString()! : "invalid");
        if (wrongOrigin)
        {
            request.Headers.Remove("Origin");
            request.Headers.Add("Origin", "https://untrusted.example");
        }

        request.Content = JsonContent.Create(new GuestInvitation(Invitation));

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(wrongOrigin ? HttpStatusCode.Forbidden : HttpStatusCode.BadRequest, response.StatusCode);
        if (!wrongOrigin)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        _mocks.Verify<IGuestControlSession>(
            session => session.RedeemInvitation(FastArg.Any<string?>(), FastArg.Any<GuestJoinRequest>()),
            TimesSpec.NeverCalled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task LeavingUsesSavedIdentityAndClearsCookieEvenWhenStopFails(bool stopFails)
    {
        using var http = await StartAsync();
        await RedeemAsync(http);
        var state = await BootstrapAsync(http);
        if (stopFails)
        {
            _session!.Setup(session => session.LeaveSavedGuestAsync(SessionId, It.IsAny<string>()))
                .ReturnsAsync(new ControlResponse("leave", ControlResponseCodes.DeviceIoFailed, false));
        }

        using var request = Mutation("/guest-session/leave", state.GetProperty("requestToken").GetString()!);

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(stopFails ? HttpStatusCode.Conflict : HttpStatusCode.OK, response.StatusCode);
        if (stopFails)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        Assert.Null(_cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]);
        _mocks.Verify<IGuestControlSession>(
            session => session.LeaveSavedGuestAsync(SessionId, FastArg.Any<string>()),
            TimesSpec.Once);
        _mocks.Verify<IGuestControlSession>(
            session => session.JoinGuest(FastArg.Any<string>(), FastArg.Any<string?>(), FastArg.Any<string>()),
            TimesSpec.NeverCalled);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OfflineLeaveRejectionRetainsTheActiveControllersCookie()
    {
        using var http = await StartAsync();
        await RedeemAsync(http);
        var cookie = _cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]!.Value;
        var state = await BootstrapAsync(http);
        _session!.Setup(session => session.LeaveSavedGuestAsync(SessionId, It.IsAny<string>()))
            .ReturnsAsync(new ControlResponse("leave", ControlResponseCodes.GuestAlreadyJoined, false));
        using var request = Mutation("/guest-session/leave", state.GetProperty("requestToken").GetString()!);

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(cookie, _cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]!.Value);
        _mocks.Verify<IGuestControlSession>(
            session => session.LeaveSavedGuestAsync(SessionId, FastArg.Any<string>()),
            TimesSpec.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task ClearingBrowserCookieRequiresAntiforgeryAndDoesNotReplayLeave(bool validProof)
    {
        using var http = await StartAsync();
        await RedeemAsync(http);
        var state = await BootstrapAsync(http);
        using var request = Mutation("/guest-session/clear", validProof ? state.GetProperty("requestToken").GetString()! : "invalid");

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(validProof ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(!validProof, _cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName] is not null);
        _mocks.Verify<IGuestControlSession>(
            session => session.LeaveSavedGuestAsync(FastArg.Any<string?>(), FastArg.Any<string>()),
            TimesSpec.NeverCalled);
        _mocks.Verify<IGuestControlSession>(
            session => session.LeaveGuestAsync(FastArg.Any<string>(), FastArg.Any<string>()),
            TimesSpec.NeverCalled);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TamperedCookieIsRemovedWithoutTryingToAttach()
    {
        using var http = await StartAsync();
        _cookies.Add(http.BaseAddress!, new Cookie(GuestSessionEndpoint.CookieName, "tampered", "/"));

        var state = await BootstrapAsync(http);

        Assert.Equal("no-session", state.GetProperty("code").GetString());
        Assert.Null(_cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]);
        _mocks.Verify<IGuestControlSession>(
            session => session.GetSavedGuestSession(FastArg.Any<string?>()),
            TimesSpec.NeverCalled);
        _mocks.Verify<IGuestControlSession>(
            session => session.JoinGuest(FastArg.Any<string>(), FastArg.Any<string?>(), FastArg.Any<string>()),
            TimesSpec.NeverCalled);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task InvalidRedemptionLifetimeReturnsBadGatewayProblemDetailsWithoutSavingCookie()
    {
        using var http = await StartAsync();
        var state = await BootstrapAsync(http);
        _session!.Setup(session => session.RedeemInvitation(InvitationId, It.IsAny<GuestJoinRequest>()))
            .Returns(new GuestRedemptionResponse("redeem", ControlResponseCodes.InvitationRedeemed, true, null, null));
        using var request = Mutation("/guest-session/redeem", state.GetProperty("requestToken").GetString()!);
        request.Content = JsonContent.Create(new GuestInvitation(Invitation));

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Null(_cookies.GetCookies(http.BaseAddress!)[GuestSessionEndpoint.CookieName]);
    }

    private static HttpRequestMessage Mutation(string path, string requestToken, bool publicOrigin = false)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Origin", publicOrigin ? "https://guest.example" : LocalOrigin);
        request.Headers.Add("X-CSRF-TOKEN", requestToken);
        return request;
    }

    private static async Task<JsonElement> BootstrapAsync(HttpClient http)
    {
        using var response = await http.GetAsync("/guest-session", TestContext.Current.CancellationToken);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    private static async Task RedeemAsync(HttpClient http)
    {
        var state = await BootstrapAsync(http);
        using var request = Mutation("/guest-session/redeem", state.GetProperty("requestToken").GetString()!);
        request.Content = JsonContent.Create(new GuestInvitation(Invitation));
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<HttpClient> StartAsync(bool publicOrigin = false)
    {
        _session = _mocks.GetOrCreateMock<IGuestControlSession>().AsMoq();
        _session.Setup(session => session.AuthenticateInvitation(Invitation)).Returns(InvitationId);
        _session.Setup(session => session.RedeemInvitation(InvitationId, It.IsAny<GuestJoinRequest>()))
            .Returns(new GuestRedemptionResponse("redeem", ControlResponseCodes.InvitationRedeemed, true, Credential, _clock.GetUtcNow().AddHours(24)));
        _session.Setup(session => session.AuthenticateGuestSession(Credential)).Returns(SessionId);
        _session.Setup(session => session.GetSavedGuestSession(SessionId))
            .Returns(new SavedGuestSession(false, _clock.GetUtcNow().AddHours(24), true));
        _session.Setup(session => session.LeaveSavedGuestAsync(SessionId, It.IsAny<string>()))
            .ReturnsAsync(new ControlResponse("leave", ControlResponseCodes.Stopped, true));

        var builder = WebApplication.CreateBuilder();
        builder.Configuration["AllowedHosts"] = "*";
        builder.Logging.ClearProviders();
        builder.Services.AddGuestSession();
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.Services.AddSingleton(_mocks.GetOrCreateMock<IGuestControlSession>().Instance);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddProblemDetails();
        _app = builder.Build();
        _app.Urls.Add("http://127.0.0.1:0");
        _app.UseWebSockets();
        _app.UseGuestAccessPolicy(new() { GuestPort = 5001, Hostname = publicOrigin ? "https://guest.example" : string.Empty });
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseAntiforgery();
        _app.MapGuestSession();
        await _app.StartAsync(TestContext.Current.CancellationToken);
        return CreateClient(publicOrigin);
    }

    private HttpClient CreateClient(bool publicOrigin = false)
    {
        var client = new HttpClient(new HttpClientHandler { CookieContainer = _cookies, CheckCertificateRevocationList = true }, disposeHandler: true);
        try
        {
            client.BaseAddress = new(_app!.Urls.Single());
            client.DefaultRequestHeaders.Host = publicOrigin ? "guest.example" : "127.0.0.1:5001";
            if (publicOrigin)
            {
                client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
            }

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
