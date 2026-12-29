using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Intraportal;

public sealed record SetupRequest(string Token,string Username,string Password,SiteSettings Site,bool Examples=true);
public sealed record LoginRequest(string Username,string Password,string? CaptchaId,string? Captcha);
public sealed record PasswordRequest(string CurrentPassword,string NewPassword);

public sealed class Bootstrap(string configDir)
{
    private readonly string file=Path.Combine(configDir,"setup-token.txt");
    private string? token;
    public void Prepare()
    {
        token=Environment.GetEnvironmentVariable("PORTAL_SETUP_TOKEN");
        if(string.IsNullOrWhiteSpace(token))
        {
            token=File.Exists(file)?File.ReadAllText(file).Trim():Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            if(token.Length<12) throw new InvalidOperationException("初始化凭据过短");
            File.WriteAllText(file,token);
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(file,UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        else if(token.Length<12) throw new InvalidOperationException("PORTAL_SETUP_TOKEN 至少需要 12 个字符");
    }
    public bool Matches(string? input) => token!=null && CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(token),Encoding.UTF8.GetBytes(input?.Trim()??""));
    public void Finish()
    {
        token=null;
        if(File.Exists(file)) File.Delete(file);
    }
}

public static class AuthEndpoints
{
    const string Scheme=CookieAuthenticationDefaults.AuthenticationScheme;
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/setup",Setup).RequireRateLimiting("login");
        app.MapPost("/api/login",Login).RequireRateLimiting("login");
        app.MapGet("/api/captcha",Challenge).RequireRateLimiting("captcha");
        app.MapPost("/api/logout",async (HttpContext c)=>{
            if(c.User.Identity?.IsAuthenticated==true) await ProxyModule.LogoutAsync(c);
            await c.SignOutAsync(Scheme);
            return Results.Ok(new {ok=true});
        });
        app.MapPost("/api/password",ChangePassword).RequireRateLimiting("login");
    }
    public static Task SignIn(HttpContext c,PortalUser u)
    {
        var claims=new List<Claim>{
            new(ClaimTypes.NameIdentifier,u.Id),new(ClaimTypes.Name,u.Username),
            new("portal_stamp",u.Stamp),new("sid",Convert.ToHexString(RandomNumberGenerator.GetBytes(24)))
        };
        if(u.IsAdmin)claims.Add(new(ClaimTypes.Role,"admin"));
        return c.SignInAsync(Scheme,new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme)),
            new AuthenticationProperties{IsPersistent=true,AllowRefresh=true});
    }

    public static async Task ValidateCookie(CookieValidatePrincipalContext ctx)
    {
        var user=await ctx.HttpContext.RequestServices.GetRequiredService<AccessService>().CurrentAsync(ctx.Principal!);
        if(user==null || ctx.Principal!.FindFirstValue("portal_stamp")!=user.Stamp)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(Scheme);
        }
    }

    static async Task<IResult> Setup(SetupRequest request,HttpContext c,Bootstrap init,PortalDb portal,
        IdentityDb db,IPasswordHasher<PortalUser> hasher)
    {
        Check.Require(!await db.Users.AnyAsync(),"初始化已经完成",409);
        Check.Require(init.Matches(request.Token),"初始化凭据不正确，请读取 config/setup-token.txt 或检查启动环境变量",403);
        Check.Site(request.Site);
        var u=new PortalUser{Id=Guid.NewGuid().ToString("N"),Username=Check.Username(request.Username),IsAdmin=true};
        u.NormalizedName=Check.Normalize(u.Username);
        Check.Password(request.Password,new(false,4,2));
        if(request.Password.Length<8)u.MinLength=4;
        u.Hash=hasher.HashPassword(u,request.Password);
        await using var tx=await db.Database.BeginTransactionAsync();
        db.Users.Add(u);
        await db.SaveChangesAsync();
        var previous=await portal.Sites.SingleOrDefaultAsync();
        if(previous==null)portal.Sites.Add(request.Site);
        else portal.Entry(previous).CurrentValues.SetValues(request.Site);
        if(request.Examples && !await portal.Categories.AnyAsync()) Examples.Seed(portal,db);
        await db.SaveChangesAsync();
        await portal.SaveChangesAsync();
        await tx.CommitAsync();
        init.Finish();
        await SignIn(c,u);
        return Results.Ok(new {ok=true});
    }

    static Task<PortalUser?> FindAsync(IdentityDb db,string? username)
    {
        var name=Check.Normalize(username);
        return db.Users.SingleOrDefaultAsync(x=>x.NormalizedName==name);
    }
    static async Task<IResult> Challenge(string? username,IdentityDb db,AccessService access,Captcha captcha)
    {
        if(username?.Length is >0 and <=64 && await FindAsync(db,username) is {Enabled:true} user
            && !await access.ExpiredAsync(user) && AccessService.Policy(user,await access.MembershipAsync(user)).Captcha)
            return Results.Ok(captcha.Create(user.Id));
        return Results.Ok(new {required=false,id="",image=""});
    }
    static async Task<IResult> Login(LoginRequest request,HttpContext c,IdentityDb db,AccessService access,
        Captcha captcha,IPasswordHasher<PortalUser> hasher)
    {
        var u=await FindAsync(db,request.Username);
        bool ask=u is {Enabled:true} && !await access.ExpiredAsync(u)
               && AccessService.Policy(u,await access.MembershipAsync(u)).Captcha;
        if(ask && !captcha.Consume(u!.Id,request.CaptchaId,request.Captcha))
            return Results.BadRequest(new {error="请输入正确的图形验证码",captchaRequired=true});
        if(u==null || !u.Enabled || await access.ExpiredAsync(u) || request.Password is not {Length:>0 and <=256}
           || hasher.VerifyHashedPassword(u,u.Hash,request.Password)==PasswordVerificationResult.Failed)
            return Results.Json(new {error="账号或密码错误，或账号已停用",captchaRequired=ask},statusCode:401);
        if(c.User.Identity?.IsAuthenticated==true)await ProxyModule.LogoutAsync(c);
        await SignIn(c,u);
        return Results.Ok(new {ok=true});
    }
    static async Task<IResult> ChangePassword(PasswordRequest request,HttpContext c,IdentityDb db,AccessService access,
        IPasswordHasher<PortalUser> hasher)
    {
        var user=await access.CurrentAsync(c.User);
        if(user==null)return Results.Json(new {error="请先登录"},statusCode:401);
        Check.Require(hasher.VerifyHashedPassword(user,user.Hash,request.CurrentPassword)!=PasswordVerificationResult.Failed,"当前密码不正确");
        Check.Password(request.NewPassword,AccessService.Policy(user,await access.MembershipAsync(user)));
        user.Hash=hasher.HashPassword(user,request.NewPassword);
        user.Stamp=Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        await SsoModule.RevokeUserAsync(db,user.Id);
        await SignIn(c,user);
        return Results.Ok(new {ok=true});
    }
}
