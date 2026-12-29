using System.Reflection;
using System.Text.Json;
using Intraportal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

await CheckExpiry();
CheckCaptcha();
CheckRules();

static void Expect(bool condition, string test)
{
    if (!condition) throw new InvalidOperationException(test);
}

static async Task CheckExpiry()
{
    var clock = new TestClock();
    await using var provider = new ServiceCollection()
        .AddSingleton<TimeProvider>(clock)
        .AddSingleton(new PortalSettings("", "8080", "", Microsoft.Extensions.Logging.LogLevel.None))
        .AddDbContext<IdentityDb>(o => { o.UseSqlite("Data Source=:memory:"); o.UseOpenIddict(); })
        .AddDbContext<PortalDb>(o => o.UseSqlite("Data Source=:memory:"))
        .AddScoped<AccessService>()
        .BuildServiceProvider();
    await using var scope = provider.CreateAsyncScope();
    var services = scope.ServiceProvider;
    var identity = services.GetRequiredService<IdentityDb>();
    var portal = services.GetRequiredService<PortalDb>();
    var access = services.GetRequiredService<AccessService>();
    foreach (DbContext db in new DbContext[] { identity, portal })
    {
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
    }
    portal.Sites.Add(new SiteSettings { TimeZone = "Asia/Shanghai" });
    Examples.Seed(portal, identity);
    await portal.SaveChangesAsync();
    var user = new PortalUser { Id = "today", NormalizedName = "TODAY", ExpiresOn = "2030-06-30" };
    identity.Users.AddRange(user,
        new PortalUser { Id = "later", NormalizedName = "LATER", ExpiresOn = "2030-07-01" },
        new PortalUser { Id = "permanent", NormalizedName = "PERMANENT" });
    await identity.SaveChangesAsync();
    identity.ChangeTracker.Clear();

    await ExpirationWorker.DisableExpiredAsync(services);
    Expect(await access.CanAccessAsync(user.Id, "files"), "截止日 23:59:59 仍可使用");
    clock.Advance(TimeSpan.FromSeconds(1));
    Expect(!await access.CanAccessAsync(user.Id, "files"), "次日零点，后台尚未运行也必须拒绝");
    Expect((await identity.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).Enabled, "尚未落库停用");
    await ExpirationWorker.DisableExpiredAsync(services);
    var disabled = await identity.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
    Expect(!disabled.Enabled && disabled.Stamp != user.Stamp, "后台停用账号并失效会话");
    Expect(await identity.Users.CountAsync(u => u.Enabled) == 2, "未到期和无截止日账号不受影响");
    Console.WriteLine("PASS Asia/Shanghai midnight, request checks and background deactivation");
}

static void CheckCaptcha()
{
    var clock = new TestClock();
    var captcha = new Captcha(clock);
    // Isolated test instance. Read its generated answer without exposing a production test API.
    var entries = (Dictionary<string, (string Name, string Code, DateTimeOffset End)>)
        typeof(Captcha).GetField("entries", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(captcha)!;
    (string Id, string Answer) Create()
    {
        var data = JsonSerializer.SerializeToElement(captcha.Create("alice"));
        const string prefix="data:image/svg+xml;base64,";
        var image=data.GetProperty("image").GetString()!;
        Expect(image.StartsWith(prefix), "返回验证码图片");
        var svg=System.Xml.Linq.XElement.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(image[prefix.Length..])));
        Expect(svg.Value=="" && svg.Elements().Count(e=>e.Name.LocalName=="path" && e.Attribute("transform")!=null)==5,
            "五个字符各用一条矢量路径，图片内无明文");
        var id = data.GetProperty("id").GetString()!;
        var code=entries[id].Code;
        Expect(code.Length==5 && code.Any(char.IsAsciiDigit) && code.Any(char.IsAsciiLetter)
            && code.All(char.IsAsciiLetterOrDigit) && !code.Any("01BGILOQSZ".Contains), "五位数字和字母混合，避开易混字符");
        return (id, code);
    }
    for (var i=0;i<100;i++)
    {
        var challenge=Create();
        Expect(captcha.Consume("alice",challenge.Id,challenge.Answer.ToLowerInvariant()),"接受小写答案");
    }
    var (id, answer) = Create();
    clock.Advance(TimeSpan.FromSeconds(119));
    Expect(captcha.Consume("alice", id, answer), "有效期内正确答案");
    Expect(!captcha.Consume("alice", id, answer), "成功后不能重复使用");
    (id, answer) = Create();
    Expect(!captcha.Consume("alice", id, "wrong") && !captcha.Consume("alice", id, answer), "答错后作废");
    (id, answer) = Create();
    Expect(!captcha.Consume("bob", id, answer), "验证码绑定用户");
    (id, answer) = Create();
    clock.Advance(TimeSpan.FromMinutes(2));
    Expect(!captcha.Consume("alice", id, answer), "恰好两分钟过期");
    Console.WriteLine("PASS mixed alphanumeric CAPTCHA paths, case-insensitive input, single use, wrong answer, binding and expiration");
}

static void CheckRules()
{
    var category = new Category { Id = "work", Visible = true };
    var app = new PortalApp { Id = "files", CategoryId = category.Id };
    var user = new PortalUser { GroupIds = ["family", "children"] };
    var a = new UserGroup { Id = "family", MinLength = 12, Strength = 2, Captcha = false };
    var b = new UserGroup { Id = "children", MinLength = 8, Strength = 4, Captcha = true };
    var outsider = new UserGroup { Id = "other", MinLength = 64 };
    Expect(AccessService.Policy(user, [a,b,outsider]) == new LoginPolicy(true,12,4), "组要求按字段从严，忽略无关组");
    user.Captcha = false;
    user.MinLength = 10;
    Expect(AccessService.Policy(user, [a,b]) == new LoginPolicy(false,10,4), "个人设置覆盖指定字段");
    Expect(AccessService.Policy(new PortalUser(), [a,b]) == new LoginPolicy(false,8,2), "无组时使用默认要求");

    Rule Item(bool? show, bool? allow) => new("app", app.Id, show, allow);
    Rule Folder(bool? show, bool? allow) => new("category", category.Id, show, allow);
    void Case(string label, Rule[] own, Rule[] first, Rule[] second, bool visible, bool access)
    {
        user.Rules = own;
        a.Rules = first;
        b.Rules = second;
        foreach (var groups in new UserGroup[][] { [a,b], [b,a] })
        {
            var result = new PermissionView(user, groups).Check(app, category);
            Expect((result.Visible, result.Access) == (visible, access), label);
        }
    }
    Case("继承应用分组默认", [], [], [], true, true);
    app.Visible = false;
    Case("应用默认优先，访问联动", [], [], [], false, false);
    Case("两组分别授权", [], [Item(true,null)], [Item(null,true)], true, true);
    Case("组冲突从严", [], [Item(true,false)], [Folder(false,true)], false, false);
    Case("同组单应用覆盖分组", [], [Folder(false,false),Item(true,true)], [], true, true);
    Case("个人单应用覆盖个人分组", [Folder(false,false),Item(true,true)], [], [], true, true);
    Case("个人分组优先于组授权", [Folder(true,true)], [Item(false,false)], [], true, true);
    Case("显示不覆盖禁令", [Item(true,null)], [Folder(null,false)], [], true, false);
    Case("隐藏保留明确访问权", [Item(false,null)], [Item(null,true)], [], false, true);
    Case("个人只授权时仍可隐藏", [Item(null,true)], [Item(false,false)], [], false, true);
    Console.WriteLine("PASS 3 login policies and 10 visibility/access cases in both group orders");
}

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = new(2030, 6, 30, 15, 59, 59, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan delta) => now += delta;
}
