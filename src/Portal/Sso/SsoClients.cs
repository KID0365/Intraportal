using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Intraportal;

internal sealed record SsoClient(string? ClientId, string AppId, string Name,
    string[] RedirectUris, bool RequirePkce, bool Enabled);

internal static class SsoClients
{
    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/admin/clients");
        routes.MapGet("", List);
        routes.MapPost("", (SsoClient input, IOpenIddictApplicationManager applications,
            IOpenIddictTokenManager tokens, AccessService access) =>
            Save(null, input, applications, tokens, access));
        routes.MapPut("/{clientId}", (string clientId, SsoClient input, IOpenIddictApplicationManager applications,
            IOpenIddictTokenManager tokens, AccessService access) =>
            Save(clientId, input, applications, tokens, access));
        routes.MapDelete("/{clientId}", async (string clientId, IOpenIddictApplicationManager applications) =>
        {
            var client = await applications.FindByClientIdAsync(clientId) ?? throw AdminEndpoints.Missing();
            await applications.DeleteAsync(client);
            return AdminEndpoints.Ok();
        });
        routes.MapPost("/{clientId}/rotate", async (string clientId, IOpenIddictApplicationManager applications,
            IOpenIddictTokenManager tokens) =>
        {
            var client = await applications.FindByClientIdAsync(clientId) ?? throw AdminEndpoints.Missing();
            var secret = NewSecret();
            await applications.UpdateAsync(client, secret);
            await tokens.RevokeByApplicationIdAsync((await applications.GetIdAsync(client))!);
            return Results.Ok(new {clientId, secret});
        });
    }

    private static string NewSecret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static async Task<SsoClient> Read(IOpenIddictApplicationManager applications, object client)
    {
        var properties = await applications.GetPropertiesAsync(client);
        return new(
            await applications.GetClientIdAsync(client),
            properties.TryGetValue("appId", out var id) ? id.GetString() ?? "" : "",
            await applications.GetDisplayNameAsync(client) ?? "",
            (await applications.GetRedirectUrisAsync(client)).ToArray(),
            await applications.HasRequirementAsync(client, Requirements.Features.ProofKeyForCodeExchange),
            properties.TryGetValue("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True);
    }

    private static async Task<IResult> List(IOpenIddictApplicationManager applications)
    {
        var results = new List<SsoClient>();
        await foreach (var client in applications.ListAsync())
            results.Add(await Read(applications, client));
        return Results.Ok(results.OrderBy(x => x.ClientId));
    }

    private static async Task<IResult> Save(string? id, SsoClient input, IOpenIddictApplicationManager applications,
        IOpenIddictTokenManager tokens, AccessService access)
    {
        var clientId = id ?? input.ClientId?.Trim() ?? "";
        Check.Require(clientId is not ("." or "..") && Regex.IsMatch(clientId, @"\A[A-Za-z0-9_.-]{1,80}\z"), "客户端 ID 请使用 1 到 80 个英文字母、数字、横线、点或下划线");
        Check.Require(input.RedirectUris is {Length: > 0 and <= 32}, "请填写 1 至 32 个 HTTPS 回调地址");
        var app = await access.AppAsync(input.AppId) ?? throw new BadHttpRequestException("应用不存在");
        Check.Require(app.Mode == "oidc", "请先将应用接入方式设为 OIDC");
        var client = await applications.FindByClientIdAsync(clientId);
        if (id is null && client != null) throw new BadHttpRequestException("客户端 ID 已被使用", 409);
        if (id != null && client is null) throw AdminEndpoints.Missing();

        var d = new OpenIddictApplicationDescriptor();
        if (client != null) await applications.PopulateAsync(d, client);
        d.ClientId = clientId;
        d.DisplayName = Check.Title(input.Name, "客户端名称");
        d.ClientType = ClientTypes.Confidential;
        d.ConsentType = ConsentTypes.Implicit;
        d.Properties["appId"] = JsonSerializer.SerializeToElement(app.Id);
        d.Properties["enabled"] = JsonSerializer.SerializeToElement(input.Enabled);
        d.Permissions.Clear();
        d.Requirements.Clear();
        d.RedirectUris.Clear();
        foreach (var uri in input.RedirectUris)
        {
            var raw = uri?.Trim() ?? "";
            if (raw.Length > 2048 || raw.Any(char.IsWhiteSpace) || raw.Contains('\\') || raw.Contains('*') ||
                !Uri.TryCreate(raw, UriKind.Absolute, out var callback) || callback.Scheme != Uri.UriSchemeHttps ||
                callback.UserInfo.Length != 0 || callback.Fragment.Length != 0 || callback.Host.Length == 0)
                throw new BadHttpRequestException("请填写完整的 HTTPS 回调地址，不支持通配符、用户信息或片段");
            d.RedirectUris.Add(callback);
        }
        if (input.RequirePkce) d.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        if (input.Enabled) d.Permissions.UnionWith([
            Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.Revocation,
            Permissions.GrantTypes.AuthorizationCode, Permissions.ResponseTypes.Code,
            Permissions.Scopes.Profile, Permissions.Scopes.Email, Permissions.Prefixes.Scope + "groups"
        ]);
        try
        {
            if (client == null)
            {
                var secret = NewSecret();
                d.ClientSecret = secret;
                await applications.CreateAsync(d);
                return Results.Ok(new {clientId, secret});
            }
            await applications.UpdateAsync(client, d);
            await tokens.RevokeByApplicationIdAsync((await applications.GetIdAsync(client))!);
            return AdminEndpoints.Ok();
        }
        catch (OpenIddictExceptions.ValidationException)
        {
            throw new BadHttpRequestException("客户端注册参数无效，请核对客户端 ID 和回调地址");
        }
    }

    internal static async Task<bool> Allowed(IOpenIddictApplicationManager applications,
        AccessService access, string? clientId, string userId)
    {
        if (string.IsNullOrEmpty(clientId) || await applications.FindByClientIdAsync(clientId) is not { } client)
            return false;
        var settings = await Read(applications, client);
        return settings.Enabled && await access.AppAsync(settings.AppId) is { Mode: "oidc" } &&
            await access.CanAccessAsync(userId, settings.AppId);
    }

    internal static async Task RemoveAppAsync(IOpenIddictApplicationManager applications, string appId)
    {
        var remove = new List<object>();
        await foreach (var client in applications.ListAsync())
            if ((await Read(applications, client)).AppId == appId) remove.Add(client);
        foreach (var client in remove) await applications.DeleteAsync(client);
    }
}
