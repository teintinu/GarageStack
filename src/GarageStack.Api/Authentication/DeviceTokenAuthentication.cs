using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace GarageStack.Api.Authentication;

/// <summary>
/// Personal device token for the iPhone app: "Authorization: Bearer gsd_..." signs in as the
/// owner with full access to the same endpoints a browser session can use. The token is a single
/// deployment secret (MOBILE_DEVICE_TOKEN), separate from the read-only API tokens, and is meant
/// to be embedded in a privately installed app. It has no account key, so account-scoped
/// settings and API token management stay unavailable; vehicle data and commands work.
/// </summary>
internal static class DeviceTokenAuthentication
{
    public const string Scheme = "DeviceToken";

    private const string BearerPrefix = "Bearer ";
    private const string TokenPrefix = "gsd_";

    public static bool HasBearerToken(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith(BearerPrefix + TokenPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static string? ConfiguredToken(IConfiguration configuration)
    {
        var token = configuration["MOBILE_DEVICE_TOKEN"]?.Trim();
        return string.IsNullOrEmpty(token) ? null : token;
    }

    internal static bool Matches(string presented, string configured)
    {
        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configured));
        return CryptographicOperations.FixedTimeEquals(presentedHash, configuredHash);
    }

    internal sealed class Handler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IConfiguration configuration) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(AuthenticateResult.NoResult());

            var presented = header[BearerPrefix.Length..].Trim();
            var configured = ConfiguredToken(configuration);
            if (configured is null || !presented.StartsWith(TokenPrefix, StringComparison.Ordinal))
                return Task.FromResult(AuthenticateResult.NoResult());

            if (!Matches(presented, configured))
                return Task.FromResult(AuthenticateResult.Fail("Unknown device token"));

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "iPhone")],
                DeviceTokenAuthentication.Scheme);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), DeviceTokenAuthentication.Scheme)));
        }
    }
}
