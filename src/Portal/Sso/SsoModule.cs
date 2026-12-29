using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Intraportal;

public static class SsoModule
{
    public static void Add(WebApplicationBuilder builder, string configDir)
    {
        var signing = Certificate(configDir, "signing", X509KeyUsageFlags.DigitalSignature);
        var encryption = Certificate(configDir, "encryption", X509KeyUsageFlags.KeyEncipherment);
        builder.Services.AddOpenIddict()
            .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<IdentityDb>())
            .AddServer(o =>
            {
                o.SetAuthorizationEndpointUris("connect/authorize")
                    .SetJsonWebKeySetEndpointUris("connect/jwks")
                    .SetTokenEndpointUris("connect/token")
                    .SetUserInfoEndpointUris("connect/userinfo")
                    .SetRevocationEndpointUris("connect/revoke");
                o.AllowAuthorizationCodeFlow();
                o.RegisterScopes(Scopes.Profile, Scopes.Email, "groups");
                o.AddSigningCertificate(signing).AddEncryptionCertificate(encryption);
                o.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2));
                o.SetAccessTokenLifetime(TimeSpan.FromMinutes(15));
                o.UseAspNetCore().EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough().EnableUserInfoEndpointPassthrough();
            });
    }

    // Only the configured public HTTPS origin is an identity provider. Local HTTP
    // remains available for setup and ordinary navigation.
    public static void Use(WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/connect") ||
                ctx.Request.Path.StartsWithSegments("/.well-known"))
            {
                var site = await ctx.RequestServices.GetRequiredService<AccessService>().SiteAsync();
                var host = ctx.Request.Host;
                if (!ctx.Request.IsHttps || !Uri.TryCreate(site.PublicUrl, UriKind.Absolute, out var issuer)
                    || issuer.Scheme != Uri.UriSchemeHttps ||
                    (host.Port ?? 443) != issuer.Port ||
                    !string.Equals(host.Host, issuer.Host, StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.StatusCode = 400;
                    await ctx.Response.WriteAsJsonAsync(new {error = "OIDC 仅在站点中配置的 HTTPS 门户地址上可用，请检查域名及反向代理设置。"});
                    return;
                }
                // Keep one issuer even when the proxy forwards an explicit :443.
                ctx.Request.Host = HostString.FromUriComponent(issuer);
            }
            await next(ctx);
        });
    }

    public static async Task InitAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-7);
        await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(cutoff);
        await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(cutoff);
    }

    public static void Map(WebApplication app)
    {
        SsoClients.Map(app);
        SsoFlow.Map(app);
    }

    public static async Task RevokeUserAsync(IdentityDb db, string userId)
    {
        ProxyModule.RevokeUser(userId);
        await db.Set<OpenIddictEntityFrameworkCoreToken>()
            .Where(t => t.Subject == userId && t.Status == Statuses.Valid)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, Statuses.Revoked));
        await db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .Where(t => t.Subject == userId && t.Status == Statuses.Valid)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, Statuses.Revoked));
    }

    public static async Task RemoveAppAsync(IServiceProvider services, string id)
    {
        ProxyModule.RemoveApp(id);
        await SsoClients.RemoveAppAsync(services.GetRequiredService<IOpenIddictApplicationManager>(), id);
    }

    // These are internal OpenIddict credentials, independent from the reverse
    // proxy TLS certificate. The whole config/keys directory travels together.
    private static X509Certificate2 Certificate(string configDir, string purpose, X509KeyUsageFlags usage)
    {
        string file = Path.Combine(configDir, "keys", "oidc-" + purpose + ".pfx");
        if (!File.Exists(file))
        {
            using var rsa = RSA.Create(3072);
            var request = new CertificateRequest("CN=Intraportal-" + purpose, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddYears(10));
            var pending = file + ".new";
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(pending, options))
                stream.Write(cert.Export(X509ContentType.Pfx));
            File.Move(pending,file);
        }
        return X509CertificateLoader.LoadPkcs12FromFile(file, null, X509KeyStorageFlags.EphemeralKeySet);
    }
}
