namespace Intraportal;

public static class Examples
{
    public static void Seed(PortalDb portal, IdentityDb identity)
    {
        identity.Groups.AddRange(
            new UserGroup {Id="family",Name="家庭组",Description="家庭成员，按需加入"},
            new UserGroup {Id="children",Name="儿童组",Description="示例：要求验证码，限制文件管理",Captcha=true,
                Rules=[new("app","files",null,false)]});
        portal.Categories.AddRange(
            new Category{Id="media",Name="影音与生活",Icon="tv",Order=1,Visible=true},
            new Category{Id="work",Name="文件与协作",Icon="folder",Order=2,Visible=true});
        void Item(string id,string name,string icon,int order,string category,bool guest=false,string mode="link",string upstream="")
            => portal.Apps.Add(new PortalApp{Id=id,Name=name,Icon=icon,Order=order,CategoryId=category,Mode=mode,
                Url=$"https://{id}.example.com/",UpstreamUrl=upstream,Guest=guest?true:null});
        Item("jellyfin","Jellyfin","jellyfin",1,"media",true,"oidc","http://jellyfin:8096");
        Item("photos","家庭相册","photos",2,"media");
        Item("music","音乐库","music",3,"media");
        Item("books","电子书","book",4,"media");
        Item("radio","网络电台","radio",5,"media",true);
        Item("news","家庭公告","news",6,"media",true);
        Item("files","文件管理","files",7,"work",false,"proxy","http://filebrowser:80");
        Item("quantum","共享空间","box",8,"work",false,"oidc","http://quantum:80");
        Item("notes","家庭笔记","notes",9,"work");
    }
}
