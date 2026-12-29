using System.Net;
using System.Threading.RateLimiting;
using Intraportal;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder=WebApplication.CreateBuilder(args);
var configDir=Path.GetFullPath(builder.Configuration["PORTAL_CONFIG"]??"config");
var runtimeDir=Path.GetFullPath(builder.Configuration["PORTAL_RUNTIME"]??"runtime");
foreach(var sub in new[]{"keys","icons","backgrounds"})Directory.CreateDirectory(Path.Combine(configDir,sub));
var settings=PortalSettings.Load(configDir);
builder.Services.AddSingleton(settings);
// Explicit URLs take priority. Only bind all interfaces by default inside the container.
builder.Configuration["HTTP_PORTS"]="";
if(string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
{
    var container=string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),"true",StringComparison.OrdinalIgnoreCase);
    var address=container?"http://*:":"http://127.0.0.1:";
    builder.WebHost.UseUrls(settings.HttpPorts.Split(';').Select(port=>address+port).ToArray());
}
builder.Logging.ClearProviders();
if(settings.Level!=LogLevel.None)
{
    builder.Logging.AddSimpleConsole(o=>{o.SingleLine=true;o.TimestampFormat="yyyy-MM-dd HH:mm:ss ";});
    builder.Logging.SetMinimumLevel(settings.Level);
    // Framework request diagnostics may contain query strings, tokens or form values.
    builder.Logging.AddFilter("Microsoft",LogLevel.Warning < settings.Level ? settings.Level : LogLevel.Warning);
    builder.Logging.AddFilter("Microsoft.Hosting.Lifetime",settings.Level);
    builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics",LogLevel.None);
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command",LogLevel.None);
    builder.Logging.AddFilter("OpenIddict",LogLevel.None);
}
foreach(var sub in new[]{"logs","cache","temp"})Directory.CreateDirectory(Path.Combine(runtimeDir,sub));
Environment.SetEnvironmentVariable("ASPNETCORE_TEMP",Path.Combine(runtimeDir,"temp"));
var hasIdentity=File.Exists(Path.Combine(configDir,"identity.db"));
if(hasIdentity!=File.Exists(Path.Combine(configDir,"portal.db")) ||
   (hasIdentity && new[]{"signing","encryption"}.Any(name=>!File.Exists(Path.Combine(configDir,"keys","oidc-"+name+".pfx")))))
    throw new InvalidOperationException("配置缺少数据库或 OIDC 密钥，请从同一份备份还原整个配置目录。");
string Database(string name)=>new SqliteConnectionStringBuilder{DataSource=Path.Combine(configDir,name),ForeignKeys=true,DefaultTimeout=10}.ToString();
builder.Services.AddDbContext<PortalDb>(opt=>opt.UseSqlite(Database("portal.db")));
builder.Services.AddDbContext<IdentityDb>(opt=>{opt.UseSqlite(Database("identity.db"));opt.UseOpenIddict();});
builder.Services.AddDataProtection().SetApplicationName("Intraportal")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(configDir,"keys")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new Bootstrap(configDir));
builder.Services.AddSingleton<Captcha>();
builder.Services.AddScoped<IPasswordHasher<PortalUser>,PasswordHasher<PortalUser>>();
builder.Services.AddScoped<AccessService>();
builder.Services.AddHostedService<ExpirationWorker>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o=>{
        o.Cookie.Name="intra.session"+Uri.EscapeDataString(settings.BaseURL);
        o.Cookie.Path=settings.BaseURL.Length==0?"/":settings.BaseURL;
        o.Cookie.HttpOnly=true;
        o.Cookie.SameSite=SameSiteMode.Lax;
        o.Cookie.SecurePolicy=CookieSecurePolicy.SameAsRequest;
        o.LoginPath="/login";
        o.ExpireTimeSpan=TimeSpan.FromDays(3);
        o.SlidingExpiration=true;
        o.Events.OnValidatePrincipal=AuthEndpoints.ValidateCookie;
    });
builder.Services.AddAuthorization();
builder.Services.Configure<ForwardedHeadersOptions>(o=>{
    o.ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedProto|ForwardedHeaders.XForwardedHost;
    foreach(var proxy in settings.TrustedProxies.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
    {
        if(IPAddress.TryParse(proxy,out var ip))o.KnownProxies.Add(ip);
        else o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
    }
});
builder.Services.AddRateLimiter(o=>{
    o.RejectionStatusCode=429;
    foreach(var (name,limit) in new[]{("login",30),("captcha",120)})
        o.AddPolicy(name,http=>RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString()??"local",
            _=>new(){PermitLimit=limit,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
    o.OnRejected=async (e,token)=>await e.HttpContext.Response.WriteAsJsonAsync(new{error="操作过于频繁，请稍后再试"},token);
});
builder.WebHost.ConfigureKestrel(o=>{
    o.Limits.MaxRequestBodySize=6*1024*1024;
    o.ResponseHeaderEncodingSelector=name=>name.Equals("X-Intra-User", StringComparison.OrdinalIgnoreCase)
        ? System.Text.Encoding.UTF8 : null;
});
SsoModule.Add(builder,configDir);
var app=builder.Build();
await using(var scope=app.Services.CreateAsyncScope())
{
    var db=scope.ServiceProvider.GetRequiredService<IdentityDb>();
    var portal=scope.ServiceProvider.GetRequiredService<PortalDb>();
    await db.Database.EnsureCreatedAsync();
    await portal.Database.EnsureCreatedAsync();
    await portal.EnsureCategoryLinksAsync();
    var first=!await db.Users.AnyAsync();
    if(first!=(!await portal.Sites.AnyAsync()))
        throw new InvalidOperationException("门户数据不完整，请还原同一次备份中的两份数据库。");
    // The legacy order migration reads complete app rows.
    await portal.EnsureAppRemarksAsync();
    await portal.EnsureCategoryOrdersAsync();
    await portal.EnsureBackgroundModesAsync();
    if(first)app.Services.GetRequiredService<Bootstrap>().Prepare();
}
await SsoModule.InitAsync(app);

// Serialize configuration mutations in this single-instance, two-store application.
var writes=new SemaphoreSlim(1,1);
app.UseForwardedHeaders();
if(settings.Level!=LogLevel.None)app.Use(PortalLog.Request);
if(settings.BaseURL.Length!=0)
{
    // UsePathBase alone also accepts requests outside the mount.
    app.Use(async (c,next)=>{
        if(!c.Request.Path.StartsWithSegments(settings.BaseURL,StringComparison.Ordinal,out var rest))
        {
            c.Response.StatusCode=404;
            return;
        }
        if(!rest.HasValue)
        {
            c.Response.Redirect(settings.BaseURL+"/"+c.Request.QueryString,true,true);
            return;
        }
        await next(c);
    });
    app.UsePathBase(settings.BaseURL);
}
app.Use(async (c,next)=>{
    if(c.Request.Path.Equals("/index.html"))c.Request.Path="/";
    var isApi=c.Request.Path.StartsWithSegments("/api");
    var mutation=isApi&&!HttpMethods.IsGet(c.Request.Method)&&!HttpMethods.IsHead(c.Request.Method);
    c.Response.Headers["X-Content-Type-Options"]="nosniff";
    c.Response.Headers["Referrer-Policy"]="no-referrer";
    c.Response.Headers["X-Frame-Options"]="DENY";
    if(isApi)c.Response.Headers.CacheControl="no-store";
    if(mutation && c.Request.Headers["X-Portal"]!="1")
    {
        c.Response.StatusCode=403;
        await c.Response.WriteAsJsonAsync(new {error="仅允许门户内的请求"});
        return;
    }
    var serialized=mutation && !c.Request.Path.StartsWithSegments("/api/login") && !c.Request.Path.StartsWithSegments("/api/uploads");
    if(serialized)await writes.WaitAsync(c.RequestAborted);
    try {await next(c);}
    catch(OperationCanceledException) when (c.RequestAborted.IsCancellationRequested){}
    catch(Exception ex) when(!c.Response.HasStarted)
    {
        var (code,message)=ex switch {
            BadHttpRequestException bad=>(bad.StatusCode,bad.StatusCode==400 && bad.InnerException!=null?"请求格式有误":bad.Message),
            DbUpdateException _=>(409,"保存失败，请检查数据是否重复或被其他记录引用"),
            InvalidDataException _=>(400,"数据格式无效"),
            _=>(500,"服务处理异常，请查看门户运行日志")
        };
        if(code>=500 || ex is DbUpdateException)
            app.Logger.LogError("门户请求异常 {ExceptionType}，请求编号 {RequestId}",ex.GetType().Name,c.TraceIdentifier);
        c.Response.StatusCode=code;
        await c.Response.WriteAsJsonAsync(new {error=message});
    }
    finally{if(serialized)writes.Release();}
});
var webPath=Path.GetFullPath(builder.Configuration["PORTAL_WEB"]??Path.Combine(app.Environment.ContentRootPath,"wwwroot"));
var web=Directory.Exists(webPath)?new PhysicalFileProvider(webPath):null;
var index=Path.Combine(webPath,"index.html");
var html=File.Exists(index)?File.ReadAllText(index).Replace("<head>","<head><base href=\""+settings.BaseURL+"/\">"):null;
if(web!=null)app.UseStaticFiles(new StaticFileOptions{FileProvider=web});
app.UseRouting();
app.UseRateLimiter();
SsoModule.Use(app);
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (c,next)=>{
    if(c.Request.Path.StartsWithSegments("/api/admin"))
    {
        var account=await c.RequestServices.GetRequiredService<AccessService>().CurrentAsync(c.User);
        if(account is not {IsAdmin:true})
        {
            c.Response.StatusCode=account==null?401:403;
            await c.Response.WriteAsJsonAsync(new {error="需要管理员权限"});
            return;
        }
    }
    await next(c);
});
AuthEndpoints.Map(app);
AdminEndpoints.Map(app);
CatalogEndpoints.Map(app,configDir);
SsoModule.Map(app);
ProxyModule.Map(app);
app.MapGet("/health",()=>Results.Ok(new {status="ok"}));
app.MapFallback((HttpContext c)=>{
    if(new[]{"/api","/proxy","/connect","/.well-known","/uploads"}.Any(x=>c.Request.Path.StartsWithSegments(x)))return Results.NotFound();
    if(html==null)return Results.Text("前端尚未构建。请参阅 README.md。",statusCode:503);
    c.Response.Headers.CacheControl="no-cache";
    c.Response.Headers["Content-Security-Policy"]="default-src 'self'; img-src 'self' http: https: data: blob:; style-src 'self' 'unsafe-inline'; font-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
    return Results.Content(html,"text/html; charset=utf-8");
});
await app.RunAsync();
