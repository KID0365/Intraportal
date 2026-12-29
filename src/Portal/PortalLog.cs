using Microsoft.AspNetCore;

namespace Intraportal;

internal static class PortalLog
{
    // Record only known route templates and fixed explanations. Never log query
    // strings, form contents, cookies, authorization headers or client secrets.
    public static async Task Request(HttpContext context, RequestDelegate next)
    {
        await next(context);
        var status = context.Response.StatusCode;
        // OIDC reports some denials in a redirect back to the client (HTTP 302).
        var oidcError = context.GetOpenIddictServerResponse()?.Error;
        var level = status >= 400 || oidcError != null ? LogLevel.Error : LogLevel.Debug;
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Intraportal.Request");
        if (!logger.IsEnabled(level)) return;

        var mount = context.RequestServices.GetRequiredService<PortalSettings>().BaseURL;
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var path = context.Request.Path;
        var outside = mount.Length != 0 && !path.StartsWithSegments(mount, StringComparison.Ordinal);
        var label = route is null or "{*path:nonfile}" ? "/*" : route;
        var reason = oidcError switch
        {
            "access_denied" => "OIDC access_denied，请检查账号对该应用的访问权限",
            "login_required" => "OIDC login_required，需要登录或重新验证",
            "invalid_client" => "OIDC invalid_client，请核对客户端标识和密钥",
            "invalid_grant" => "OIDC invalid_grant，请核对授权码、回调地址及 PKCE",
            "unauthorized_client" => "OIDC unauthorized_client，请检查客户端启用状态和授权方式",
            not null => "OIDC 请求被拒绝，请检查客户端参数及回调地址",
            null => null
        };
        reason ??= status switch
        {
            404 when outside => "路径不含 baseURL，请检查 Nginx 是否保留前缀",
            403 when path.StartsWithSegments(mount + "/api") && context.Request.Headers["X-Portal"] != "1" &&
                     !HttpMethods.IsGet(context.Request.Method) => "缺少有效的 X-Portal 请求头",
            400 when path.StartsWithSegments(mount + "/.well-known") || path.StartsWithSegments(mount + "/connect")
                => "OIDC 请求被拒绝，请检查 HTTPS、站点域名、受信代理及客户端参数",
            400 => "请求参数或验证码无效",
            401 when route == "/api/login" => "登录失败，请检查凭据和账号状态",
            401 => "登录凭据缺失或失效",
            403 when path.StartsWithSegments(mount + "/proxy") => "代理认证拒绝，请检查入口地址、代理转发、会话及应用权限",
            403 => "访问被拒绝，请检查身份和权限",
            404 => "未找到资源",
            413 => "请求体超过限制",
            429 => "请求频率超过限制",
            >= 500 => "服务处理失败",
            _ => Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(status)
        };
        logger.Log(level, "HTTP {Status} {Method} {Route} {Reason}，请求编号 {RequestId}",
            status, context.Request.Method, mount + label, reason, context.TraceIdentifier);
    }
}
