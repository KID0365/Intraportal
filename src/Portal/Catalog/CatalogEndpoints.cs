using Microsoft.EntityFrameworkCore;

namespace Intraportal;

internal static class CatalogEndpoints
{
    public static void Map(WebApplication app,string configDir)
    {
        app.MapGet("/api/state",State);
        app.MapPut("/api/preferences",SavePreferences);
        app.MapPost("/api/uploads",async(HttpContext c,AccessService access)=>{
            if(await access.CurrentAsync(c.User)==null)return Results.Json(new {error="请先登录"},statusCode:401);
            Check.Require(c.Request.HasFormContentType,"请选择图片");
            var form=await c.Request.ReadFormAsync();
            var file=form.Files.GetFile("file")??throw new BadHttpRequestException("请选择图片");
            Check.Require(file.Length is >12 and <=5*1024*1024,"请选择不超过 5 MB 的图片");
            await using var src=file.OpenReadStream();
            var head=new byte[12];
            await src.ReadExactlyAsync(head);
            string ext=Classify(head);
            var name=Guid.NewGuid().ToString("N")+ext;
            var folder=form["kind"]=="background"?"backgrounds":"icons";
            await using(var dest=new FileStream(Path.Combine(configDir,folder,name),FileMode.CreateNew,FileAccess.Write))
            {
                await dest.WriteAsync(head);
                await src.CopyToAsync(dest);
            }
            return Results.Ok(new {url="/uploads/"+name});
        });
        app.MapGet("/uploads/{name}",(string name,HttpContext c)=>{
            if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[a-f0-9]{32}\.(png|jpg|webp|gif)\z"))return Results.NotFound();
            var path=Path.Combine(configDir,"icons",name);
            if(!File.Exists(path))path=Path.Combine(configDir,"backgrounds",name);
            if(!File.Exists(path))return Results.NotFound();
            c.Response.Headers["Content-Security-Policy"]="default-src 'none'; sandbox";
            return Results.File(path,Path.GetExtension(name) switch {
                ".png"=>"image/png",".webp"=>"image/webp",".gif"=>"image/gif",_=>"image/jpeg"});
        });
    }

    private static string Classify(ReadOnlySpan<byte> h)
    {
        if(h.StartsWith(new byte[]{137,80,78,71,13,10,26,10}))return ".png";
        if(h.StartsWith(new byte[]{255,216,255}))return ".jpg";
        if(h.StartsWith("RIFF"u8) && h[8..].StartsWith("WEBP"u8))return ".webp";
        if(h.StartsWith("GIF89a"u8)||h.StartsWith("GIF87a"u8))return ".gif";
        throw new BadHttpRequestException("仅支持 PNG、JPG、GIF 或 WebP 图片");
    }
    private static async Task<IResult> SavePreferences(Preferences input,PortalDb portal,AccessService access,HttpContext c)
    {
        var user=await access.CurrentAsync(c.User);
        if(user==null)return Results.Json(new {error="请先登录"},statusCode:401);
        input.Background=Check.Image(input.Background);
        if(string.IsNullOrEmpty(input.BackgroundMode))input.BackgroundMode=null;
        else Check.BackgroundMode(input.BackgroundMode);
        input.Theme=(input.Theme??"").Trim();
        input.Layout=(input.Layout??"").Trim();
        Check.Require(input.Theme.Length<=40 && input.Layout.Length<=40,"主题或布局无效");
        var desktop=await portal.Desktops.FindAsync(user.Id);
        if(desktop==null) {desktop=new Desktop{UserId=user.Id};portal.Desktops.Add(desktop);}
        var apps=await portal.Apps.ToListAsync();
        var cats=await portal.Categories.ToDictionaryAsync(x=>x.Id);
        var view=new PermissionView(user,await access.MembershipAsync(user));
        var byCategory=cats.Keys.ToDictionary(id=>id,_=>new HashSet<string>());
        foreach(var app in apps)
            foreach(var id in view.Check(app,app.CategoriesIn(cats)).VisibleCategoryIds)
                byCategory[id].Add(app.Id);
        var visible=byCategory.Values.SelectMany(ids=>ids).ToHashSet();
        var old=desktop.Preferences;
        // Only groups explicitly changed in this request are replaced. [] means inherit.
        var orders=old.CategoryOrders??new();
        foreach(var (id,order) in input.CategoryOrders??new())
        {
            if(!byCategory.TryGetValue(id,out var members) || members.Count==0)
                throw new BadHttpRequestException("分组已变更，请刷新后重试");
            Check.AppOrder(order,members);
            if(order.Length==0)orders.Remove(id);
            else
            {
                // Preserve positions that are temporarily hidden from this account.
                var pending=new Queue<string>(order);
                var previous=orders.GetValueOrDefault(id,[]);
                var merged=previous.Select(x=>members.Contains(x)?pending.Dequeue():x).ToList();
                merged.AddRange(pending);
                orders[id]=merged.ToArray();
            }
        }
        input.CategoryOrders=orders.Count==0?null:orders;
        input.Order=(input.Order??[]).Where(visible.Contains).Concat(old.Order.Where(id=>!visible.Contains(id))).Distinct().ToArray();
        input.Icons=(input.Icons??new()).Where(kv=>visible.Contains(kv.Key)).ToDictionary(x=>x.Key,x=>Check.Image(x.Value,true));
        foreach(var pair in old.Icons.Where(x=>!visible.Contains(x.Key)))input.Icons[pair.Key]=pair.Value;
        desktop.Preferences=input;
        await portal.SaveChangesAsync();
        return Results.Ok(new {ok=true});
    }

    private static async Task<IResult> State(HttpContext c,AccessService access,PortalDb portal,IdentityDb db)
    {
        bool initialized=await db.Users.AnyAsync();
        var site=await access.SiteAsync();
        if(!initialized)return Results.Ok(new {initialized=false,site,user=(object?)null,preferences=new Preferences(),apps=Array.Empty<object>(),categories=Array.Empty<object>()});
        var u=await access.CurrentAsync(c.User);
        var allCats=await portal.Categories.OrderBy(x=>x.Order).ThenBy(x=>x.Id).ToListAsync();
        var apps=await portal.Apps.OrderBy(x=>x.Order).ThenBy(x=>x.Id).ToListAsync();
        var cats=allCats.ToDictionary(x=>x.Id);
        var prefs=new Preferences();
        PermissionView? permissions=null;
        if(u!=null)
        {
            var groups=await access.MembershipAsync(u);
            permissions=new PermissionView(u,groups);
            u.Effective=AccessService.Policy(u,groups);
            prefs=(await portal.Desktops.FindAsync(u.Id))?.Preferences??new();
        }
        var entries=new List<object>();
        var shown=new HashSet<string>();
        var byCategory=cats.Keys.ToDictionary(id=>id,_=>new HashSet<string>());
        foreach(var a in apps)
        {
            var categories=a.CategoriesIn(cats);
            var permission=permissions?.Check(a,categories);
            var categoryIds=permission?.VisibleCategoryIds ??
                categories.Where(group=>a.Guest??group.Guest).Select(group=>group.Id).ToArray();
            if(categoryIds.Length==0)continue;
            bool allowed=permission?.Access??true;
            entries.Add(new {a.Id,categoryId=categoryIds[0],categoryIds,a.Name,a.Icon,a.Order,a.Url,a.Mode,canAccess=allowed});
            foreach(var id in categoryIds)byCategory[id].Add(a.Id);
            shown.Add(a.Id);
        }
        prefs.Order=prefs.Order.Where(shown.Contains).ToArray();
        prefs.Icons=prefs.Icons.Where(p=>shown.Contains(p.Key)).ToDictionary();
        if(prefs.CategoryOrders is { } orders)
        {
            prefs.CategoryOrders=null;
            foreach(var (id,order) in orders)
            {
                if(!byCategory.TryGetValue(id,out var members))continue;
                var filtered=order.Where(members.Contains).ToArray();
                if(filtered.Length>0)(prefs.CategoryOrders??=new())[id]=filtered;
            }
        }
        return Results.Ok(new {
            initialized,
            site=new {site.Name,site.PublicUrl,site.HomeBackground,site.HomeBackgroundMode,
                site.LoginBackground,site.LoginBackgroundMode,site.Logo,site.Theme,site.Layout,site.TimeZone},
            user=u==null?null:new {u.Id,u.Username,u.Email,u.IsAdmin,u.ExpiresOn,u.Effective},
            preferences=prefs,
            categories=allCats.Where(cat=>byCategory[cat.Id].Count>0).Select(cat=>new {
                cat.Id,cat.Name,cat.Icon,cat.Order,appOrder=cat.AppOrder.Where(byCategory[cat.Id].Contains).ToArray()
            }),
            apps=entries
        });
    }
}
