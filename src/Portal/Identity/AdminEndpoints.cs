using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Intraportal;

internal static class AdminEndpoints
{
    private record CategoryOrder(string[] Order);
    internal static IResult Ok()=>Results.Ok(new {ok=true});
    internal static BadHttpRequestException Missing()=>new("记录不存在或已删除",404);

    public static void Map(WebApplication app)
    {
        var r=app.MapGroup("/api/admin");
        r.MapGet("/state",async (IdentityDb db,PortalDb portal,AccessService access)=>{
            var users=await db.Users.AsNoTracking().OrderBy(u=>u.Username).ToListAsync();
            var groups=await db.Groups.AsNoTracking().OrderBy(g=>g.Name).ToListAsync();
            foreach(var user in users)
            {
                user.Effective=AccessService.Policy(user,groups);
                if(await access.ExpiredAsync(user)) user.Enabled=false;
            }
            return Results.Ok(new {
                site=await access.SiteAsync(),users,groups,
                categories=await portal.Categories.OrderBy(c=>c.Order).ThenBy(c=>c.Id).ToListAsync(),
                apps=await portal.Apps.OrderBy(a=>a.Order).ThenBy(a=>a.Id).ToListAsync()
            });
        });

        r.MapPut("/site",async (SiteSettings site,PortalDb portal)=>{
            Check.Site(site);
            var current=await portal.Sites.SingleAsync();
            portal.Entry(current).CurrentValues.SetValues(site);
            await portal.SaveChangesAsync();
            return Ok();
        });

        r.MapGet("/preview/{userId}",async (string userId,IdentityDb db,PortalDb portal,AccessService access)=>{
            var u=await db.Users.FindAsync(userId)??throw Missing();
            var rules=new PermissionView(u,await access.MembershipAsync(u));
            bool active=u.Enabled && !await access.ExpiredAsync(u);
            var cats=await portal.Categories.ToDictionaryAsync(x=>x.Id);
            var apps=await portal.Apps.ToListAsync();
            return Results.Ok(apps.Select(a=>active?rules.Check(a,a.CategoriesIn(cats)):
                new Decision(a.Id,false,false,"账号停用或到期","账号停用或到期")));
        });

        r.MapPost("/users",(HttpContext c,PortalUser user,IdentityDb db,PortalDb portal,AccessService access,IPasswordHasher<PortalUser> password)=>
            SaveUser(null,c,user,db,portal,access,password));
        r.MapPut("/users/{id}",(string id,HttpContext c,PortalUser user,IdentityDb db,PortalDb portal,AccessService access,IPasswordHasher<PortalUser> password)=>
            SaveUser(id,c,user,db,portal,access,password));
        r.MapDelete("/users/{id}",async (string id,HttpContext c,IdentityDb db,PortalDb portal)=>{
            Check.Require(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!=id,"不能删除当前登录账号",403);
            var user=await db.Users.FindAsync(id)??throw Missing();
            await SsoModule.RevokeUserAsync(db,id);
            db.Users.Remove(user);
            await db.SaveChangesAsync();
            await portal.Desktops.Where(d=>d.UserId==id).ExecuteDeleteAsync();
            return Ok();
        });
        r.MapPost("/groups",(UserGroup group,IdentityDb db,PortalDb portal)=>SaveGroup(null,group,db,portal));
        r.MapPut("/groups/{id}",(string id,UserGroup group,IdentityDb db,PortalDb portal)=>SaveGroup(id,group,db,portal));
        r.MapDelete("/groups/{id}",async(string id,IdentityDb db)=>{
            var group=await db.Groups.FindAsync(id)??throw Missing();
            Check.Require(!(await db.Users.AsNoTracking().ToListAsync()).Any(u=>u.GroupIds.Contains(id)),"请先移除该组的所有成员",409);
            db.Groups.Remove(group);
            await db.SaveChangesAsync();
            return Ok();
        });
        r.MapPost("/categories",(Category category,PortalDb portal)=>SaveCategory(null,category,portal));
        r.MapPut("/categories/{id}",(string id,Category category,PortalDb portal)=>SaveCategory(id,category,portal));
        r.MapPut("/category-order",async(CategoryOrder input,PortalDb portal)=>{
            var categories=await portal.Categories.ToDictionaryAsync(c=>c.Id);
            if(input.Order==null || input.Order.Length!=categories.Count || !categories.Keys.ToHashSet().SetEquals(input.Order))
                throw new BadHttpRequestException("排序列表与当前应用分组不符，请刷新后重试",409);
            for(var i=0;i<input.Order.Length;i++)categories[input.Order[i]].Order=i+1;
            await portal.SaveChangesAsync();
            return Ok();
        });
        r.MapPut("/categories/{id}/order",async(string id,CategoryOrder input,PortalDb portal)=>{
            var category=await portal.Categories.FindAsync(id)??throw Missing();
            var members=await portal.Apps.Where(a=>a.CategoryId==id || a.AdditionalCategories.Any(link=>link.CategoryId==id))
                .Select(a=>a.Id).ToHashSetAsync();
            Check.AppOrder(input.Order,members);
            category.SetAppOrder(input.Order);
            await portal.SaveChangesAsync();
            return Ok();
        });
        r.MapDelete("/categories/{id}",async(string id,IdentityDb db,PortalDb portal)=>{
            var category=await portal.Categories.FindAsync(id)??throw Missing();
            Check.Require(!await portal.Apps.AnyAsync(a=>a.CategoryId==id || a.AdditionalCategories.Any(link=>link.CategoryId==id)),
                "请先从所属应用中移除这个分组",409);
            portal.Categories.Remove(category);
            await portal.SaveChangesAsync();
            await ClearRules(db,"category",id);
            return Ok();
        });
        r.MapPost("/apps",(PortalApp item,PortalDb portal)=>SaveApp(null,item,portal));
        r.MapPut("/apps/{id}",(string id,PortalApp item,PortalDb portal)=>SaveApp(id,item,portal));
        r.MapDelete("/apps/{id}",async(string id,IdentityDb db,PortalDb portal,HttpContext c)=>{
            var item=await portal.Apps.FindAsync(id)??throw Missing();
            await SsoModule.RemoveAppAsync(c.RequestServices,id);
            await using var tx=await portal.Database.BeginTransactionAsync();
            await RemoveAppFromOrders(portal,id,item.CategoryIds,deleted:true);
            portal.Apps.Remove(item);
            await portal.SaveChangesAsync();
            await ClearRules(db,"app",id);
            await tx.CommitAsync();
            return Ok();
        });
    }

    private static async Task RemoveAppFromOrders(PortalDb portal,string appId,string[] removed,bool deleted=false)
    {
        if(removed.Length==0 && !deleted)return;
        foreach(var category in await portal.Categories.Where(c=>removed.Contains(c.Id)).ToListAsync())
            category.SetAppOrder(category.AppOrder.Where(id=>id!=appId).ToArray());
        foreach(var desktop in await portal.Desktops.ToListAsync())
        {
            var prefs=desktop.Preferences;
            if(deleted)
            {
                prefs.Order=prefs.Order.Where(id=>id!=appId).ToArray();
                prefs.Icons.Remove(appId);
            }
            if(prefs.CategoryOrders is { } orders)
            {
                foreach(var id in removed)
                {
                    if(!orders.TryGetValue(id,out var order))continue;
                    var remaining=order.Where(x=>x!=appId).ToArray();
                    if(remaining.Length==0)orders.Remove(id);
                    else orders[id]=remaining;
                }
                if(orders.Count==0)prefs.CategoryOrders=null;
            }
            desktop.Preferences=prefs;
        }
    }

    private static async Task ClearRules(IdentityDb db,string kind,string id)
    {
        var users=await db.Users.ToListAsync();
        var groups=await db.Groups.ToListAsync();
        foreach(var scope in users.Cast<IPolicy>().Concat(groups))
            scope.Rules=scope.Rules.Where(r=>r.Target!=kind||r.TargetId!=id).ToArray();
        await db.SaveChangesAsync();
    }

    private static async Task<IResult> SaveUser(string? id,HttpContext c,PortalUser u,IdentityDb db,PortalDb portal,
        AccessService access,IPasswordHasher<PortalUser> hasher)
    {
        u.Id=id??Guid.NewGuid().ToString("N");
        var groups=await Check.UserAsync(u,db,portal);
        bool changedPassword=!string.IsNullOrEmpty(u.Password);
        if(id==null||changedPassword)
        {
            Check.Password(u.Password,AccessService.Policy(u,groups));
            u.Hash=hasher.HashPassword(u,u.Password!);
            u.Password=null;
        }
        if(await access.ExpiredAsync(u))u.Enabled=false;
        bool myself=c.User.FindFirstValue(ClaimTypes.NameIdentifier)==id;
        var invalidate=false;
        if(id==null) db.Users.Add(u);
        else
        {
            var old=await db.Users.FindAsync(id)??throw Missing();
            if(myself)
            {
                Check.Require(u.IsAdmin,"管理员不能取消自己的管理员权限",403);
                Check.Require(u.Enabled,"不能停用当前账号或将其设置为已到期",403);
            }
            invalidate=changedPassword || !u.Enabled || u.IsAdmin!=old.IsAdmin || old.Username!=u.Username;
            if(!changedPassword)u.Hash=old.Hash;
            if(!invalidate)u.Stamp=old.Stamp;
            db.Entry(old).CurrentValues.SetValues(u);
        }
        await db.SaveChangesAsync();
        if(invalidate)await SsoModule.RevokeUserAsync(db,u.Id);
        if(invalidate && myself)await AuthEndpoints.SignIn(c,u);
        return Ok();
    }

    private static async Task<IResult> SaveGroup(string? id,UserGroup g,IdentityDb db,PortalDb portal)
    {
        g.Name=Check.Title(g.Name,"用户组名称");
        g.Description=g.Description?.Trim()??"";
        Check.Require(g.Description.Length<=1000,"分组说明过长");
        await Check.PolicyAsync(g,portal);
        g.Id=id??Guid.NewGuid().ToString("N");
        Check.Require(!await db.Groups.AnyAsync(x=>x.Name==g.Name && x.Id!=g.Id),"用户组名称已存在",409);
        if(id==null)db.Groups.Add(g);
        else db.Entry(await db.Groups.FindAsync(id)??throw Missing()).CurrentValues.SetValues(g);
        await db.SaveChangesAsync();
        return Ok();
    }

    private static async Task<IResult> SaveCategory(string? id,Category cat,PortalDb portal)
    {
        Check.Identifier(cat.Id);
        cat.Name=Check.Title(cat.Name);
        cat.Icon=Check.Image(cat.Icon,true);
        if(id==null)
        {
            Check.Require(await portal.Categories.FindAsync(cat.Id)==null,"应用分组标识已存在",409);
            portal.Categories.Add(cat);
        }
        else
        {
            Check.Require(cat.Id==id,"分组标识不能修改");
            var old=await portal.Categories.FindAsync(id)??throw Missing();
            cat.AppOrderJson=old.AppOrderJson;
            portal.Entry(old).CurrentValues.SetValues(cat);
        }
        await portal.SaveChangesAsync();
        return Ok();
    }
    private static async Task<IResult> SaveApp(string? id,PortalApp a,PortalDb portal)
    {
        Check.Identifier(a.Id);
        a.Name=Check.Title(a.Name);
        a.Icon=Check.Image(a.Icon,true);
        Check.Require(a.Mode is "oidc" or "proxy" or "link","认证模式无效");
        a.Url=Check.Url(a.Url,"应用地址",proxy:a.Mode=="proxy");
        a.UpstreamUrl=string.IsNullOrWhiteSpace(a.UpstreamUrl)?"":Check.Url(a.UpstreamUrl,"后端地址",proxy:true);
        if(a.Mode=="proxy") Check.Require(a.UpstreamUrl!="","代理认证需要填写后端地址");
        a.Header=string.IsNullOrWhiteSpace(a.Header)?"X-Remote-User":a.Header.Trim();
        Check.Require(System.Text.RegularExpressions.Regex.IsMatch(a.Header,@"\A[A-Za-z][A-Za-z0-9-]{0,62}\z")
            && !new[]{"host","cookie","authorization","content-length","connection","transfer-encoding","upgrade","x-forwarded-host","x-forwarded-for","x-forwarded-proto"}.Contains(a.Header,StringComparer.OrdinalIgnoreCase),"身份请求头无效");
        var old=await portal.Apps.FindAsync(a.Id);
        // Older editors omit the remark. An explicit empty string clears it.
        a.Remark=a.Remark?.Trim()??old?.Remark??"";
        Check.Require(a.Remark.Length<=1000,"应用备注不能超过 1000 个字符");
        var categories=a.CategoryIds;
        // An editor from v1.0 only knows the primary category.
        if(id!=null && old!=null && !a.CategoriesSpecified)
            categories=[a.CategoryId,..old.AdditionalCategories.Select(x=>x.CategoryId)];
        categories=categories.Distinct().ToArray();
        Check.Require(categories.Length>0 && categories.All(x=>!string.IsNullOrWhiteSpace(x)) &&
            await portal.Categories.CountAsync(c=>categories.Contains(c.Id))==categories.Length,
            "请至少选择一个已有的应用分组");
        if(id==null)
        {
            Check.Require(old==null,"应用标识已存在",409);
            a.SetCategories(categories);
            portal.Apps.Add(a);
        }
        else
        {
            Check.Require(a.Id==id,"应用标识不能修改");
            if(old==null)throw Missing();
            if(old.Mode=="proxy" && (old.Mode!=a.Mode || old.Url!=a.Url || old.UpstreamUrl!=a.UpstreamUrl || old.Header!=a.Header))
                ProxyModule.RemoveApp(id);
            await RemoveAppFromOrders(portal,id,old.CategoryIds.Except(categories).ToArray());
            portal.Entry(old).CurrentValues.SetValues(a);
            old.SetCategories(categories);
        }
        await portal.SaveChangesAsync();
        return Ok();
    }
}
