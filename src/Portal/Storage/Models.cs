using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Intraportal;

// The databases share stable identifiers, not user names or display labels.
public partial class IdentityDb(DbContextOptions<IdentityDb> options) : DbContext(options)
{
    public DbSet<PortalUser> Users => Set<PortalUser>();
    public DbSet<UserGroup> Groups => Set<UserGroup>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<PortalUser>().HasIndex(u => u.NormalizedName).IsUnique();
        model.Entity<UserGroup>().HasIndex(g => g.Name).IsUnique();
    }
}

public class PortalDb(DbContextOptions<PortalDb> options) : DbContext(options)
{
    public DbSet<SiteSettings> Sites => Set<SiteSettings>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<PortalApp> Apps => Set<PortalApp>();
    public DbSet<AppCategory> AppCategories => Set<AppCategory>();
    public DbSet<Desktop> Desktops => Set<Desktop>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<PortalApp>().HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<PortalApp>().Property(x=>x.Remark).IsRequired().HasDefaultValue("");
        model.Entity<AppCategory>().HasKey(x=>new {x.AppId,x.CategoryId});
        model.Entity<AppCategory>().HasOne<Category>().WithMany().HasForeignKey(x=>x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<PortalApp>().HasMany(x=>x.AdditionalCategories).WithOne().HasForeignKey(x=>x.AppId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<PortalApp>().Navigation(x=>x.AdditionalCategories).AutoInclude();
    }

    // v1.0 already stores one required category on Apps. Only additional memberships need rows.
    public Task EnsureCategoryLinksAsync() => Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "AppCategories" (
            "AppId" TEXT NOT NULL REFERENCES "Apps" ("Id") ON DELETE CASCADE,
            "CategoryId" TEXT NOT NULL REFERENCES "Categories" ("Id") ON DELETE RESTRICT,
            PRIMARY KEY ("AppId", "CategoryId")
        );
        CREATE INDEX IF NOT EXISTS "IX_AppCategories_CategoryId" ON "AppCategories" ("CategoryId");
        """);

    public async Task EnsureAppRemarksAsync()
    {
        var exists=await Database.SqlQueryRaw<int>(
            """SELECT COUNT(*) AS Value FROM pragma_table_info('Apps') WHERE name='Remark'""").SingleAsync();
        if(exists==0)
            await Database.ExecuteSqlRawAsync("""ALTER TABLE "Apps" ADD COLUMN "Remark" TEXT NOT NULL DEFAULT ''""");
    }

    public async Task EnsureCategoryOrdersAsync()
    {
        var exists=await Database.SqlQueryRaw<int>(
            """SELECT COUNT(*) AS Value FROM pragma_table_info('Categories') WHERE name='AppOrderJson'""").SingleAsync();
        if(exists!=0)return;

        // Before 1.2 a single personal order applied to both layouts. Split it just once.
        await using var tx=await Database.BeginTransactionAsync();
        await Database.ExecuteSqlRawAsync("""ALTER TABLE "Categories" ADD COLUMN "AppOrderJson" TEXT NOT NULL DEFAULT '[]'""");
        var apps=await Apps.AsNoTracking().ToListAsync();
        var members=apps.SelectMany(a=>a.CategoryIds.Select(id=>(Category:id,App:a.Id)))
            .GroupBy(x=>x.Category).ToDictionary(g=>g.Key,g=>g.Select(x=>x.App).ToHashSet());
        foreach(var desktop in await Desktops.ToListAsync())
        {
            var prefs=desktop.Preferences;
            if(prefs.Order.Length==0)continue;
            foreach(var (id,ids) in members)
            {
                var order=prefs.Order.Where(ids.Contains).ToArray();
                if(order.Length>0)(prefs.CategoryOrders??=new())[id]=order;
            }
            desktop.Preferences=prefs;
        }
        await SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task EnsureBackgroundModesAsync()
    {
        // Existing installations displayed both images with object-fit: cover.
        var columns=await Database.SqlQueryRaw<string>("""SELECT name AS Value FROM pragma_table_info('Sites')""").ToListAsync();
        if(columns.Contains("LoginBackgroundMode") && columns.Contains("HomeBackgroundMode"))return;
        await using var tx=await Database.BeginTransactionAsync();
        if(!columns.Contains("LoginBackgroundMode"))
            await Database.ExecuteSqlRawAsync("""ALTER TABLE "Sites" ADD COLUMN "LoginBackgroundMode" TEXT NOT NULL DEFAULT 'cover'""");
        if(!columns.Contains("HomeBackgroundMode"))
            await Database.ExecuteSqlRawAsync("""ALTER TABLE "Sites" ADD COLUMN "HomeBackgroundMode" TEXT NOT NULL DEFAULT 'cover'""");
        await tx.CommitAsync();
    }
}

public class AppCategory
{
    public string AppId {get;set;} = "";
    public string CategoryId {get;set;} = "";
}

public record Rule(string Target, string TargetId, bool? Visible, bool? Access);
public record LoginPolicy(bool Captcha, int MinLength, int Strength);

public interface IPolicy
{
    bool? Captcha {get;set;}
    int? MinLength {get;set;}
    int? Strength {get;set;}
    Rule[] Rules {get;set;}
}

public class UserGroup : IPolicy
{
    [Key] public string Id {get;set;} = "";
    public string Name {get;set;} = "";
    public string Description {get;set;} = "";
    public bool? Captcha {get;set;}
    public int? MinLength {get;set;}
    public int? Strength {get;set;}
    [JsonIgnore] public string RulesJson {get;set;} = "[]";
    [NotMapped] public Rule[] Rules
    {
        get => JsonSerializer.Deserialize<Rule[]>(RulesJson)!;
        set => RulesJson = JsonSerializer.Serialize(value ?? []);
    }
}

public class PortalUser : IPolicy
{
    [Key] public string Id {get;set;} = "";
    public string Username {get;set;} = "";
    [JsonIgnore] public string NormalizedName {get;set;} = "";
    [JsonIgnore] public string Hash {get;set;} = "";
    [JsonIgnore] public string Stamp {get;set;} = Guid.NewGuid().ToString("N");
    public string? Email {get;set;}
    public bool IsAdmin {get;set;}
    public bool Enabled {get;set;} = true;
    public string? ExpiresOn {get;set;}
    public bool? Captcha {get;set;}
    public int? MinLength {get;set;}
    public int? Strength {get;set;}
    [JsonIgnore] public string RulesJson {get;set;} = "[]";
    [NotMapped] public Rule[] Rules
    {
        get => JsonSerializer.Deserialize<Rule[]>(RulesJson)!;
        set => RulesJson = JsonSerializer.Serialize(value ?? []);
    }
    [JsonIgnore] public string GroupsJson {get;set;} = "[]";
    [NotMapped] public string[] GroupIds
    {
        get => JsonSerializer.Deserialize<string[]>(GroupsJson)!;
        set => GroupsJson = JsonSerializer.Serialize(value ?? []);
    }
    [NotMapped] public LoginPolicy? Effective {get;set;}
    [NotMapped] public string? Password {get;set;} // never return request models
}

public class SiteSettings
{
    [Key, JsonIgnore] public int Id {get;set;} = 1;
    public string Name {get;set;} = "家庭门户";
    public string PublicUrl {get;set;} = "";
    public string ProxyUrl {get;set;} = "http://portal:8080";
    public string TimeZone {get;set;} = "Asia/Shanghai";
    public string LoginBackground {get;set;} = "";
    public string LoginBackgroundMode {get;set;} = "cover";
    public string HomeBackground {get;set;} = "";
    public string HomeBackgroundMode {get;set;} = "cover";
    public string Theme {get;set;} = "dusk";
    public string Layout {get;set;} = "grid";
    public string Logo {get;set;} = "";
}
public class Category
{
    [Key] public string Id {get;set;} = "";
    public string Name {get;set;} = "";
    public string Icon {get;set;} = "";
    public int Order {get;set;}
    public bool Guest {get;set;}
    public bool Visible {get;set;} = true;
    [JsonIgnore] public string AppOrderJson {get;set;} = "[]";
    [NotMapped] public string[] AppOrder => JsonSerializer.Deserialize<string[]>(AppOrderJson)!;
    public void SetAppOrder(string[] ids) => AppOrderJson=JsonSerializer.Serialize(ids);
}
public class PortalApp
{
    [Key] public string Id {get;set;} = "";
    public string Name {get;set;} = "";
    public string? Remark {get;set;}
    public string Icon {get;set;} = "";
    public int Order {get;set;}
    public string CategoryId {get;set;} = "";
    [JsonIgnore] public List<AppCategory> AdditionalCategories {get;} = [];
    private string[]? requestedIds;
    [NotMapped] public string[] CategoryIds
    {
        get => requestedIds ?? [CategoryId, .. AdditionalCategories.Select(x=>x.CategoryId).Order(StringComparer.Ordinal)];
        set => requestedIds = value ?? [];
    }
    internal bool CategoriesSpecified => requestedIds != null;

    public void SetCategories(string[] ids)
    {
        requestedIds=null;
        CategoryId=ids[0];
        var extra=ids.Skip(1).ToHashSet();
        AdditionalCategories.RemoveAll(link=>!extra.Contains(link.CategoryId));
        foreach(var id in extra.Except(AdditionalCategories.Select(x=>x.CategoryId)).ToArray())
            AdditionalCategories.Add(new AppCategory{AppId=Id,CategoryId=id});
    }

    public Category[] CategoriesIn(IReadOnlyDictionary<string,Category> categories) =>
        CategoryIds.Select(id=>categories.TryGetValue(id,out var c) ? c :
            throw new BadHttpRequestException("应用分组数据不完整，请检查配置",503)).ToArray();
    public string Url {get;set;} = "";
    public string Mode {get;set;} = "link";
    public string UpstreamUrl {get;set;} = "";
    public string Header {get;set;} = "X-Remote-User";
    public bool? Guest {get;set;}
    public bool? Visible {get;set;}
}

public class Preferences
{
    public string Theme {get;set;} = "";
    public string Layout {get;set;} = "";
    public string Background {get;set;} = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? BackgroundMode {get;set;}
    public Dictionary<string,string> Icons {get;set;} = new();
    public string[] Order {get;set;} = [];
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,string[]>? CategoryOrders {get;set;}
}
public class Desktop
{
    [Key] public string UserId {get;set;} = "";
    public string Data {get;set;} = "{}";
    [NotMapped] public Preferences Preferences
    {
        get => JsonSerializer.Deserialize<Preferences>(Data)!;
        set => Data = JsonSerializer.Serialize(value);
    }
}
