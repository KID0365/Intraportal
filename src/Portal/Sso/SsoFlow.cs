using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using System.Security.Claims;
using System.Text.Json;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Intraportal;

// Registered applications are trusted by the administrator. An already logged
// in user has no extra consent screen; the portal ACL still applies every time.
internal static class SsoFlow
{
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
    private const string Groups = "groups";
    public static void Map(WebApplication app)
    {
        app.MapMethods("/connect/authorize", ["GET", "POST"], Authorize);
        app.MapPost("/connect/token", Exchange);
        app.MapMethods("/connect/userinfo", ["GET","POST"], UserInfo);
    }

    private static IResult Fail(string error, string description) =>
        Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
        }), [Scheme]);

    private static async Task<IResult> Authorize(HttpContext ctx, AccessService access,
        IOpenIddictApplicationManager applications)
    {
        var request = ctx.GetOpenIddictServerRequest()!;
        var cookie = await ctx.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var user = cookie.Succeeded ? await access.CurrentAsync(cookie.Principal!) : null;
        var issued = cookie.Properties?.IssuedUtc ?? DateTimeOffset.MinValue;
        if (user == null || request.HasPromptValue(PromptValues.Login) ||
            (request.MaxAge is long age && (DateTimeOffset.UtcNow - issued).TotalSeconds > age))
        {
            if (request.HasPromptValue(PromptValues.None))
                return Fail(Errors.LoginRequired, "Sign in to the portal to continue.");

            var parameters = ctx.Request.HasFormContentType
                ? (await ctx.Request.ReadFormAsync()).AsEnumerable()
                : ctx.Request.Query.AsEnumerable();
            var query = QueryString.Create(parameters.Where(p => p.Key != Parameters.Prompt && p.Key != Parameters.MaxAge));
            var prompt = string.Join(' ', request.GetPromptValues().Where(x => x != PromptValues.Login));
            if (prompt.Length > 0) query = query.Add(Parameters.Prompt, prompt);
            // Both navigations stay under the portal mount. The application's
            // registered redirect_uri travels unchanged in the query.
            var mount = ctx.Request.PathBase.ToUriComponent();
            var target = mount + "/connect/authorize" + query;
            return Results.LocalRedirect(QueryHelpers.AddQueryString(mount + "/login", "returnUrl", target));
        }
        if (!await SsoClients.Allowed(applications, access, request.ClientId, user.Id))
            return Fail(Errors.AccessDenied, "This portal account is not authorized for the application.");

        var identity = new ClaimsIdentity(Scheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id);
        identity.SetClaim(Claims.AuthenticationTime, issued.ToUnixTimeSeconds());
        identity.SetScopes(request.GetScopes());
        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: Scheme);
    }

    private static async Task<IResult> Exchange(HttpContext ctx, AccessService access,
        IOpenIddictApplicationManager applications)
    {
        var request = ctx.GetOpenIddictServerRequest()!;
        var grant = (await ctx.AuthenticateAsync(Scheme)).Principal;
        var user = await access.UserAsync(grant?.GetClaim(Claims.Subject));
        if (!request.IsAuthorizationCodeGrantType() || grant?.Identity is not ClaimsIdentity identity || user == null ||
            !await SsoClients.Allowed(applications, access, request.ClientId, user.Id))
            return Fail(Errors.InvalidGrant, "Account, authorization or client is no longer valid.");
        // Populate the current profile at redemption. This keeps nonce and scopes
        // from the validated code and preserves a one-member group as a JSON array.
        if (grant.HasScope(Scopes.Profile))
        {
            identity.SetClaim(Claims.Name, user.Username);
            identity.SetClaim(Claims.PreferredUsername, user.Username);
        }
        if (grant.HasScope(Scopes.Email) && !string.IsNullOrWhiteSpace(user.Email))
            identity.SetClaim(Claims.Email, user.Email);
        if (grant.HasScope(Groups))
            identity.AddClaim(new Claim(Groups, JsonSerializer.Serialize(await access.GroupsAsync(user.Id)), JsonClaimValueTypes.JsonArray));
        identity.SetDestinations(claim => claim.Type switch
        {
            Claims.Subject or Claims.Name or Claims.PreferredUsername or Claims.Email or Groups or
                Claims.AuthenticationTime => [Destinations.IdentityToken, Destinations.AccessToken],
            _ => []
        });
        return Results.SignIn(grant, authenticationScheme: Scheme);
    }

    private static async Task<IResult> UserInfo(HttpContext ctx, AccessService access,
        IOpenIddictApplicationManager applications)
    {
        var token = (await ctx.AuthenticateAsync(Scheme)).Principal;
        var user = await access.UserAsync(token?.GetClaim(Claims.Subject));
        if (token == null || user == null ||
            !await SsoClients.Allowed(applications, access, token.GetPresenters().FirstOrDefault(), user.Id))
            return Results.Json(new { error = Errors.InvalidToken }, statusCode: 401);
        var info = new Dictionary<string,object> { [Claims.Subject] = user.Id };
        if (token.HasScope(Scopes.Profile))
        {
            info[Claims.Name] = user.Username;
            info[Claims.PreferredUsername] = user.Username;
        }
        if (token.HasScope(Scopes.Email) && !string.IsNullOrWhiteSpace(user.Email))
            info[Claims.Email] = user.Email;
        if (token.HasScope(Groups)) info[Groups] = await access.GroupsAsync(user.Id);
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.Ok(info);
    }
}
