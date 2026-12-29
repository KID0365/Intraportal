using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Intraportal;

// Single container. Login grants are bound to the initiating browser, the configured
// application origin and the portal session. Restarting only loses proxy sessions.
public static class ProxyModule
{
    private sealed record Flow(string AppId,string Origin,string Path,string Nonce,DateTimeOffset End);
    private sealed record Session(string AppId,string Origin,string UserId,string Stamp,string Sid,DateTimeOffset End);
    private sealed record Grant(Flow Flow,Session User,DateTimeOffset End);
    private static readonly Dictionary<string,Flow> Flows=new();
    private static readonly Dictionary<string,Grant> Tickets=new();
    private static readonly Dictionary<string,Session> Sessions=new();
    private static readonly object Gate=new();
    static string Key()=>WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    static string Origin(Uri url)=>url.GetLeftPart(UriPartial.Authority);
    static bool OnHost(HttpContext c,Uri url)=>string.Equals(c.Request.Scheme+"://"+c.Request.Host,Origin(url),StringComparison.OrdinalIgnoreCase);
    static CookieOptions Options(Uri url,string path,int seconds)=>new(){Secure=url.Scheme=="https",HttpOnly=true,
        SameSite=SameSiteMode.Lax,Path=path,MaxAge=TimeSpan.FromSeconds(seconds)};
    static IResult Fail(int code,string message)=>Results.Json(new {error=message},statusCode:code);
    static void Purge(Func<Session,bool> predicate)
    {
        foreach(var k in Sessions.Where(x=>predicate(x.Value)).Select(x=>x.Key).ToArray()) Sessions.Remove(k);
        foreach(var k in Tickets.Where(x=>predicate(x.Value.User)).Select(x=>x.Key).ToArray()) Tickets.Remove(k);
    }
    public static void RemoveApp(string id)
    {
        lock(Gate)
        {
            Purge(s=>s.AppId==id);
            foreach(var k in Flows.Where(x=>x.Value.AppId==id).Select(x=>x.Key).ToArray()) Flows.Remove(k);
        }
    }
    public static void RevokeUser(string id) {lock(Gate) Purge(s=>s.UserId==id);}
    public static Task LogoutAsync(HttpContext c)
    {
        var sid=c.User.FindFirstValue("sid");
        lock(Gate) Purge(s=>s.Sid==sid);
        return Task.CompletedTask;
    }
    public static void Map(WebApplication app)
    {
        var baseURL=app.Services.GetRequiredService<PortalSettings>().BaseURL;
        app.MapGet("/api/admin/proxy/{appId}",async(string appId,AccessService access)=>{
            var item=await access.AppAsync(appId)??throw AdminEndpoints.Missing();
            return Results.Ok(ProxyConfig.Generate(item,await access.SiteAsync(),baseURL));
        });
        app.MapGet("/proxy/check/{id}",Verify);
        app.MapGet("/proxy/start/{id}",Start).RequireRateLimiting("captcha");
        app.MapGet("/proxy/login/{id}",Login);
        app.MapGet("/proxy/callback/{id}",Callback);
    }

    static async Task<Uri> Target(HttpContext c,string id,AccessService access,bool atApp=true)
    {
        c.Response.Headers.CacheControl="no-store";
        var a=await access.AppAsync(id);
        if(a==null||a.Mode!="proxy")throw new BadHttpRequestException("该应用未启用代理认证",403);
        var site=await access.SiteAsync();
        var url=new Uri(a.Url);
        if(!OnHost(c,atApp?url:new Uri(site.PublicUrl))) throw new BadHttpRequestException("入口地址与代理转发信息不一致，请检查站点地址和受信代理设置",403);
        return url;
    }
    static async Task<IResult> Start(HttpContext c,string id, AccessService access)
    {
        var url=await Target(c,id,access);
        var original=c.Request.Headers["X-Original-URI"].ToString();
        var prefix=url.AbsolutePath.TrimEnd('/');
        if(original.Length is 0 or >4096 || !original.StartsWith('/')||original.StartsWith("//")||original.Contains('\\')
           || original.Any(char.IsControl) || !Uri.TryCreate(url,original,out var dest) || Origin(dest)!=Origin(url)
           || (dest.AbsolutePath!=prefix&&!dest.AbsolutePath.StartsWith(prefix+"/",StringComparison.Ordinal)))
            return Fail(400,"原访问路径不属于该应用");
        var state=Key();
        var nonce=Key();
        var now=DateTimeOffset.UtcNow;
        lock(Gate)
        {
            foreach(var key in Flows.Where(f=>f.Value.End<=now).Select(f=>f.Key).ToArray())Flows.Remove(key);
            foreach(var key in Tickets.Where(f=>f.Value.End<=now).Select(f=>f.Key).ToArray())Tickets.Remove(key);
            Purge(s=>s.End<=now);
            if(Flows.Count>=2048||Sessions.Count>=10000)return Fail(429,"登录请求过多");
            Flows[state]=new(id,url.AbsoluteUri,dest.PathAndQuery,nonce,now.AddMinutes(5));
        }
        // Remove legacy root cookies before issuing narrower ones on a shared host.
        foreach(var name in new[]{"intra.flow."+id,"intra.app."+id})
            if(c.Request.Cookies.ContainsKey(name))c.Response.Cookies.Delete(name,Options(url,"/",0));
        c.Response.Cookies.Append("intra.flow."+id,nonce,Options(url,ProxyConfig.CallbackPath(id),300));
        return Results.Redirect((await access.SiteAsync()).PublicUrl+c.Request.PathBase+"/proxy/login/"+id+"?state="+state);
    }

    static async Task<IResult> Login(HttpContext c,string id,string state,AccessService access)
    {
        var url=await Target(c,id,access,false);
        Flow? flow;
        lock(Gate)Flows.TryGetValue(state,out flow);
        if(flow==null||flow.End<=DateTimeOffset.UtcNow||flow.AppId!=id||flow.Origin!=url.AbsoluteUri)
            return Fail(400,"请求已过期，请从应用入口重试");
        var user=await access.CurrentAsync(c.User);
        var sid=c.User.FindFirstValue("sid");
        if(user==null||sid==null)
        {
            var login=c.Request.PathBase+"/login";
            var target=c.Request.PathBase+"/proxy/login/"+id+"?state="+state;
            return Results.LocalRedirect(QueryHelpers.AddQueryString(login,"returnUrl",target));
        }
        if(!await access.CanAccessAsync(user.Id,id))return Fail(403,"当前账号无权访问该应用");
        var ticket=Key();
        lock(Gate)
        {
            if(!Flows.Remove(state))return Fail(400,"请求已处理");
            var now=DateTimeOffset.UtcNow;
            Tickets[ticket]=new(flow,new(id,url.AbsoluteUri,user.Id,user.Stamp,sid,now.AddHours(12)),now.AddMinutes(1));
        }
        return Results.Redirect(Origin(url)+ProxyConfig.CallbackPath(id)+"?ticket="+ticket);
    }

    static async Task<IResult> Callback(HttpContext c,string id,string ticket,AccessService access)
    {
        var url=await Target(c,id,access);
        var token=Key();
        Grant? grant;
        var flowCookie="intra.flow."+id;
        lock(Gate)
        {
            if(!Tickets.Remove(ticket,out grant)||grant.End<=DateTimeOffset.UtcNow || grant.Flow.AppId!=id
                ||grant.Flow.Origin!=url.AbsoluteUri||grant.Flow.Nonce!=c.Request.Cookies[flowCookie])
                return Fail(403,"浏览器验证失败或凭据已过期，请重新打开应用");
            Sessions[token]=grant.User;
        }
        c.Response.Cookies.Delete(flowCookie,Options(url,ProxyConfig.CallbackPath(id),0));
        c.Response.Cookies.Append("intra.app."+id,token,Options(url,url.AbsolutePath.TrimEnd('/')+"/",43200));
        return Results.Redirect(Origin(url)+grant.Flow.Path);
    }

    static async Task<IResult> Verify(HttpContext c,string id,AccessService access)
    {
        var url=await Target(c,id,access);
        var token=c.Request.Cookies["intra.app."+id]??"";
        Session? s;
        lock(Gate)Sessions.TryGetValue(token,out s);
        if(s==null || s.AppId!=id || s.Origin!=url.AbsoluteUri || s.End<=DateTimeOffset.UtcNow)
            return Results.Unauthorized();
        var user=await access.UserAsync(s.UserId);
        if(user==null||user.Stamp!=s.Stamp||!await access.CanAccessAsync(s.UserId,id))
            return Results.StatusCode(403);
        c.Response.Headers["X-Intra-User"]=user.Username;
        var rest=c.Request.Headers.Cookie.ToString().Split(';',StringSplitOptions.TrimEntries)
            .Where(v=>v.Length>0 && !v.StartsWith("intra.",StringComparison.OrdinalIgnoreCase));
        c.Response.Headers["X-Intra-Cookie"]=string.Join("; ",rest);
        return Results.NoContent();
    }
}
