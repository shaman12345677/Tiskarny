using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Tiskarny.Services;

namespace Tiskarny.Api;

public static class BearerAuth
{
    public const string Scheme = "Bearer";
    public const string Policy = "ApiBearer";
}

/// <summary>
/// Challenge bez WWW-Authenticate — jinak mobilní Safari stáhne prázdný document.txt.
/// </summary>
public sealed class BearerAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ApiTokenService tokens) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var header))
            return AuthenticateResult.NoResult();

        var value = header.ToString();
        if (!value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var plain = value["Bearer ".Length..].Trim();
        var row = await tokens.FindValidAsync(plain, Context.RequestAborted);
        if (row is null)
            return AuthenticateResult.Fail("Neplatný nebo vypršelý token.");

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, "api"),
            new Claim("token_id", row.Id.ToString("N"))
        ], BearerAuth.Scheme);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, BearerAuth.Scheme);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.ContentType = "application/json; charset=utf-8";
        return Response.WriteAsync("""{"error":"Neplatný nebo chybějící token."}""");
    }
}
