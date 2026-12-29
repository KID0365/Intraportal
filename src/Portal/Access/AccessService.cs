using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;

namespace Intraportal;

public record Decision(string AppId,bool Visible,bool Access,string VisibleSource,string AccessSource)
{
    public string[] VisibleCategoryIds {get;init;} = [];
}

public sealed class AccessService(IdentityDb identity, PortalDb portal, TimeProvider clock, PortalSettings settings)
{
    private SiteSettings? site;
    public async Task<SiteSettings> SiteAsync() =>
        site ??= await portal.Sites.AsNoTracking().SingleOrDefaultAsync()
            ?? new SiteSettings { ProxyUrl = "http://portal:" + settings.HttpPorts.Split(';')[0] };

    public Task<PortalApp?> AppAsync(string id) => portal.Apps.AsNoTracking().SingleOrDefaultAsync(a => a.Id==id);
    public async Task<bool> ExpiredAsync(PortalUser u)
    {
        if (u.ExpiresOn is null) return false;
        var today = LocalDate((await SiteAsync()).TimeZone);
        return string.CompareOrdinal(u.ExpiresOn, today)<0;
    }
    public string LocalDate(string zone) =>
        TimeZoneInfo.ConvertTime(clock.GetUtcNow(),TimeZoneInfo.FindSystemTimeZoneById(zone))
            .ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

    public async Task<PortalUser?> UserAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var u=await identity.Users.FindAsync(id);
        return u is {Enabled:true} && !await ExpiredAsync(u) ? u : null;
    }
    public Task<PortalUser?> CurrentAsync(ClaimsPrincipal principal) => UserAsync(principal.FindFirstValue(ClaimTypes.NameIdentifier));

    public async Task<UserGroup[]> MembershipAsync(PortalUser u)
    {
        if (u.GroupIds.Length == 0) return [];
        var ids=u.GroupIds;
        var groups=await identity.Groups.Where(g=>ids.Contains(g.Id)).ToArrayAsync();
        if(groups.Length!=ids.Length) throw new BadHttpRequestException("账号所属组不可用，请联系管理员",503);
        return groups;
    }
    public async Task<string[]> GroupsAsync(string userId)
    {
        var u=await UserAsync(userId);
        return u==null? [] : (await MembershipAsync(u)).Select(x=>x.Name).ToArray();
    }

    public static LoginPolicy Policy(PortalUser u,IEnumerable<UserGroup> groups)
    {
        var memberships=groups.Where(g=>u.GroupIds.Contains(g.Id)).ToArray();
        return new(u.Captcha ?? memberships.Any(g=>g.Captcha==true),
            u.MinLength ?? memberships.Select(g=>g.MinLength).Max() ?? 8,
            u.Strength ?? memberships.Select(g=>g.Strength).Max() ?? 2);
    }

    public async Task<bool> CanAccessAsync(string userId,string appId)
    {
        var u=await UserAsync(userId);
        var app=await AppAsync(appId);
        if(u==null||app==null) return false;
        var ids=app.CategoryIds;
        var cats=await portal.Categories.Where(c=>ids.Contains(c.Id)).ToArrayAsync();
        return cats.Length==ids.Length && new PermissionView(u,await MembershipAsync(u)).Check(app,cats).Access;
    }
}

public sealed class PermissionView(PortalUser user, UserGroup[] groups)
{
    readonly Rule[] personal=user.Rules;
    readonly (string Name,Rule[] Rules)[] team=groups.Select(g=>(g.Name,g.Rules)).ToArray();

    public Decision Check(PortalApp app,params Category[] categories)
    {
        // Visibility is local to each tab. Access is global to the app, even via a bookmark.
        (bool? Value,string Source) Resolve(Category? tab)
        {
            (bool?,string) ForSubject(Rule[] rules,string name)
            {
                bool? Get(string target,string id)
                {
                    var rule=rules.SingleOrDefault(x=>x.Target==target && x.TargetId==id);
                    return tab!=null ? rule?.Visible : rule?.Access;
                }
                var value=Get("app",app.Id);
                if(value.HasValue)return (value,name+" · 单个应用");
                if(tab!=null)return (Get("category",tab.Id),name+" · 应用分组");
                string? allow=null;
                foreach(var category in categories)
                {
                    var access=Get("category",category.Id);
                    if(access==null)continue;
                    var source=name+" · 应用分组"+(categories.Length>1?" "+category.Name:"");
                    if(!access.Value)return (false,source);
                    allow=source;
                }
                return allow!=null?(true,allow):(null,"");
            }
            var (own,source)=ForSubject(personal,"个人");
            if(own.HasValue) return (own,source);
            string? grant=null;
            foreach(var (name,rules) in team)
            {
                var (v,s)=ForSubject(rules,"用户组 "+name);
                if(v==false) return (false,s);
                if(v==true) grant=s;
            }
            return grant!=null ? (true,grant) : (null,"");
        }
        var shown=new List<string>();
        var reasons=new List<string>();
        foreach(var category in categories)
        {
            var (show,source)=Resolve(category);
            bool visible=show ?? app.Visible ?? category.Visible;
            if(visible)shown.Add(category.Id);
            var reason=show.HasValue ? source : app.Visible.HasValue ? "应用默认" : "应用分组默认";
            reasons.Add(categories.Length==1 ? reason : $"{category.Name}（{(visible?"显示":"隐藏")}）{reason}");
        }
        var (grant,gs)=Resolve(null);
        return new Decision(app.Id,shown.Count>0,grant ?? shown.Count>0,string.Join(" · ",reasons),
            grant.HasValue ? gs : "跟随入口显示"){VisibleCategoryIds=shown.ToArray()};
    }
}

public class ExpirationWorker(IServiceScopeFactory factory,ILogger<ExpirationWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope=factory.CreateAsyncScope();
                await DisableExpiredAsync(scope.ServiceProvider);
            }
            catch(Exception ex) when(!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex,"账号到期扫描失败，将重试");
            }
        } while(await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task DisableExpiredAsync(IServiceProvider services)
    {
        var access=services.GetRequiredService<AccessService>();
        var db=services.GetRequiredService<IdentityDb>();
        var date=access.LocalDate((await access.SiteAsync()).TimeZone);
        var ids=await db.Users.AsNoTracking().Where(u=>u.Enabled && u.ExpiresOn!=null && u.ExpiresOn!.CompareTo(date)<0)
            .Select(u=>u.Id).ToListAsync();
        foreach(var id in ids)
        {
            var stamp=Guid.NewGuid().ToString("N");
            var count=await db.Users.Where(u=>u.Id==id && u.Enabled && u.ExpiresOn!=null && u.ExpiresOn!.CompareTo(date)<0)
                .ExecuteUpdateAsync(x=>x.SetProperty(u=>u.Enabled,false).SetProperty(u=>u.Stamp,stamp));
            if(count!=0) await SsoModule.RevokeUserAsync(db,id);
        }
    }
}
