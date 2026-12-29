using System.Globalization;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Intraportal;

internal static class Check
{
    public static void Require(bool condition,string message,int status=400)
    {
        if(!condition) throw new BadHttpRequestException(message,status);
    }
    public static void AppOrder(string[]? order,HashSet<string> members) =>
        Require(order!=null && (order.Length==0 || (order.Length==members.Count && members.SetEquals(order))),
            "排序列表与当前分组不符，请刷新后重试");
    public static string Title(string? s,string field="名称",int max=80)
    {
        var value=s?.Trim() ?? "";
        Require(value.Length>0 && value.Length<=max && !value.Any(char.IsControl),$"{field}需要 1 至 {max} 个可见字符");
        return value;
    }
    public static void Identifier(string? id) =>
        Require(Regex.IsMatch(id ?? "",@"\A[A-Za-z0-9_-]{1,64}\z") &&
            id is not "__proto__" and not "constructor" and not "prototype",
            "标识仅支持 1 至 64 个字母、数字、下划线或短横线");
    public static string Username(string? raw)
    {
        var user=Title(raw,"用户名",64);
        Require(Regex.IsMatch(user,@"\A[\p{L}\p{N}_.@-]+\z"),"用户名仅支持文字、数字及 _ . @ -");
        return user;
    }
    public static string Normalize(string? s) => (s??"").Trim().Normalize().ToUpperInvariant();

    public static void Password(string? pw,LoginPolicy p)
    {
        var s=pw??"";
        Require(s.Length>=p.MinLength && s.Length<=256 && !string.IsNullOrWhiteSpace(s),
            $"密码需 {p.MinLength} 至 256 个字符");
        var types=new[]{s.Any(char.IsUpper),s.Any(char.IsLower),s.Any(char.IsDigit),s.Any(x=>!char.IsLetterOrDigit(x)&&!char.IsWhiteSpace(x))};
        Require(types.Count(t=>t)>=p.Strength,$"密码需包括大写字母、小写字母、数字和符号中的至少 {p.Strength} 类");
    }

    public static string Url(string? raw,string field,bool root=false,bool proxy=false)
    {
        var value=raw?.Trim() ?? "";
        if(value.Length is 0 or >2048 || value.Any(char.IsControl) || value.Contains('\\')
           || !Uri.TryCreate(value,UriKind.Absolute,out var url) || url.Scheme is not ("http" or "https")
           || url.UserInfo!="" || string.IsNullOrEmpty(url.Host))
            throw new BadHttpRequestException(field+"须为不含账号密码的 HTTP 或 HTTPS 网址");
        if(root) Require(url.AbsolutePath=="/" && url.Query=="" && url.Fragment=="",field+"请填写域名或 IP 和端口，不含子路径、参数或片段");
        if(proxy||root)
        {
            Require(!Regex.IsMatch(value,"[\\s;{}\"'$#\u0060<>|]") && url.Query.Length==0 && url.Fragment.Length==0,field+"不能包含空格、参数、片段或配置特殊字符");
            Require(!url.Host.Contains('%'),field+"不能包含接口标识");
        }
        return root?url.GetLeftPart(UriPartial.Authority):url.AbsoluteUri;
    }
    public static string Image(string? raw,bool icon=false)
    {
        var s=raw?.Trim() ?? "";
        if(s.Length==0 || Regex.IsMatch(s,@"\A/uploads/[a-f0-9]{32}\.(png|jpg|gif|webp)\z"))return s;
        if(icon && s.Length<=64 && !s.Any(char.IsControl) && s.IndexOfAny([':','/','\\','<','>'])<0) return s;
        return Url(s,"图片地址");
    }
    public static void BackgroundMode(string? mode) =>
        Require(mode is "cover" or "contain" or "stretch" or "tile" or "center","背景图片适应模式无效");

    public static void Site(SiteSettings s)
    {
        s.Name=Title(s.Name,"站点名称");
        s.PublicUrl=Url(s.PublicUrl,"门户地址",true);
        s.ProxyUrl=Url(s.ProxyUrl,"反代访问门户的地址",true);
        s.TimeZone=Title(s.TimeZone,"时区");
        Require(TimeZoneInfo.TryFindSystemTimeZoneById(s.TimeZone,out _),"时区无效，可使用 Asia/Shanghai");
        s.LoginBackground=Image(s.LoginBackground);
        s.HomeBackground=Image(s.HomeBackground);
        BackgroundMode(s.LoginBackgroundMode);
        BackgroundMode(s.HomeBackgroundMode);
        s.Logo=Image(s.Logo,true);
        s.Theme=Title(s.Theme,"皮肤",40);
        s.Layout=Title(s.Layout,"布局",40);
    }

    public static async Task PolicyAsync(IPolicy input,PortalDb portal)
    {
        Require(input.MinLength is null or >=4 and <=128,"口令最少字符数应为 4 至 128");
        Require(input.Strength is null or >=1 and <=4,"密码强度应为 1 至 4");
        var rules=input.Rules;
        Require(rules.Length<=5000 && rules.All(r=>r!=null) && rules.DistinctBy(r=>(r.Target,r.TargetId)).Count()==rules.Length,"权限规则包含空项或重复项");
        if(rules.Length==0)return;
        var apps=(await portal.Apps.Select(a=>a.Id).ToListAsync()).ToHashSet();
        var categories=(await portal.Categories.Select(a=>a.Id).ToListAsync()).ToHashSet();
        foreach(var r in rules)
            Require(r.Target switch {"app"=>apps.Contains(r.TargetId),"category"=>categories.Contains(r.TargetId),_=>false},"权限规则引用了不存在的应用或分组，请刷新重试");
        input.Rules=rules.Where(r=>r.Visible!=null||r.Access!=null).ToArray();
    }

    public static async Task<UserGroup[]> UserAsync(PortalUser u,IdentityDb db,PortalDb portal)
    {
        u.Username=Username(u.Username);
        u.NormalizedName=Normalize(u.Username);
        Require(!await db.Users.AnyAsync(x=>x.Id!=u.Id && x.NormalizedName==u.NormalizedName),"用户名已存在",409);
        u.Email=string.IsNullOrWhiteSpace(u.Email)?null:u.Email.Trim();
        Require(u.Email==null || (u.Email.Length<=254 && MailAddress.TryCreate(u.Email,out var address)&&address.Address==u.Email),"邮箱格式不正确");
        u.ExpiresOn=string.IsNullOrWhiteSpace(u.ExpiresOn)?null:u.ExpiresOn.Trim();
        Require(u.ExpiresOn==null || DateOnly.TryParseExact(u.ExpiresOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),"日期格式应为 yyyy-MM-dd");
        var ids=u.GroupIds.Distinct().ToArray();
        u.GroupIds=ids;
        var groups=await db.Groups.Where(g=>ids.Contains(g.Id)).ToArrayAsync();
        Require(groups.Length==ids.Length,"用户组不存在");
        await PolicyAsync(u,portal);
        return groups;
    }
}
