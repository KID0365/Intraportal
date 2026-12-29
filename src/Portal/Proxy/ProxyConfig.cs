using System.Text.RegularExpressions;

namespace Intraportal;

public static class ProxyConfig
{
    // This callback belongs to the application host, outside the portal's PathBase.
    internal static string CallbackPath(string id)=>"/_intra/"+id+"/callback";

    public static object Generate(PortalApp item,SiteSettings site,string baseURL)
    {
        Check.Identifier(item.Id);
        var id=item.Id;
        var url=new Uri(Check.Url(item.Url,"应用入口",proxy:true));
        var upstream=new Uri(Check.Url(item.UpstreamUrl,"后端地址",proxy:true));
        var service=Check.Url(site.ProxyUrl,"代理访问门户地址",true)+baseURL;
        var prefix=url.AbsolutePath.TrimEnd('/');
        var path=prefix+"/";
        Check.Require(Regex.IsMatch(path,@"\A/[a-zA-Z0-9./_~-]*\z") && !path.StartsWith("/_intra/",StringComparison.OrdinalIgnoreCase),
            "代理路径只能包含英文、数字、点、短横线、下划线、波浪号或斜线，不能占用 /_intra/");
        var tls=url.Scheme=="https";
        var extraPort=!url.IsDefaultPort;
        var protectedApp=item.Mode=="proxy";
        var host=url.IdnHost;
        if(url.HostNameType==UriHostNameType.IPv6)host="["+host.Trim('[',']')+"]";
        string authority=host+(extraPort?":"+url.Port:"");
        var pass=upstream.GetLeftPart(UriPartial.Authority)+(upstream.AbsolutePath=="/"?"":upstream.AbsolutePath.TrimEnd('/')+"/");
        var suffix=Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(id)).ToLowerInvariant();
        var rules="";
        var auth="";
        var insecure=protectedApp&&(!tls||!site.PublicUrl.StartsWith("https://",StringComparison.OrdinalIgnoreCase));
        if(protectedApp)
        {
            var check="/_intra/"+id+"/check";
            var begin="/_intra/"+id+"/start";
            var callback=CallbackPath(id);
            string Route(string location,string endpoint,bool internalOnly)=>$$"""
                location = {{location}} {
                    {{(internalOnly?"internal;":"access_log off;")}}
                    proxy_pass {{service}}/proxy/{{endpoint}}/{{id}};
                    proxy_method GET;
                    proxy_pass_request_body off;
                    proxy_set_header Content-Length "";
                    proxy_set_header Host {{authority}};
                    proxy_set_header X-Forwarded-Host {{authority}};
                    proxy_set_header X-Forwarded-Proto {{url.Scheme}};
                    proxy_set_header X-Forwarded-For $remote_addr;
                    proxy_set_header X-Original-URI $request_uri;
                    proxy_set_header Authorization "";
                    proxy_set_header Cookie $http_cookie;
                    proxy_cache off;
                    proxy_redirect off;
                }
                """;
            rules=Route(check,"check",true)+"\n"+Route(begin,"start",true)+"\n"+Route(callback,"callback",false)+"\n";
            auth=$$"""
                    auth_request {{check}};
                    error_page 401 = {{begin}};
                    auth_request_set $intra_user_{{suffix}} $upstream_http_x_intra_user;
                    auth_request_set $intra_cookie_{{suffix}} $upstream_http_x_intra_cookie;
                    proxy_set_header {{item.Header}} $intra_user_{{suffix}};
                    proxy_set_header Cookie $intra_cookie_{{suffix}};
                    proxy_cache off;
                """;
        }
        string slash=prefix==""?"":$$"""
            location = {{prefix}} {
                return 308 {{url.Scheme}}://{{authority}}{{path}}$is_args$args;
            }

            """;
        string block=rules+slash+$$"""
            location {{path}} {
            {{auth}}
                proxy_pass {{pass}};
                proxy_http_version 1.1;
                proxy_set_header Host {{authority}};
                proxy_set_header X-Forwarded-Host {{authority}};
                proxy_set_header X-Forwarded-Proto {{url.Scheme}};
                proxy_set_header X-Forwarded-Port {{url.Port}};
                proxy_set_header X-Forwarded-For $remote_addr;
                proxy_set_header Upgrade $http_upgrade;
                proxy_set_header Connection $http_connection;
                proxy_ssl_server_name on;
                proxy_buffering off;
                proxy_read_timeout 3600s;
                client_max_body_size 0;
            }
            """;
        string cert=tls?"\n    ssl_certificate /etc/nginx/certs/fullchain.pem;\n    ssl_certificate_key /etc/nginx/certs/privkey.pem;":"";
        string nginx=$$"""
            # {{id}}  ·  {{url.Scheme}}://{{authority}}{{path}}
            server {
                listen {{url.Port}}{{(tls?" ssl":"")}};
                server_name {{host}};{{cert}}
                {{block.Replace("\n","\n    ")}}
            }
            """;
        var npm=extraPort
            ?"# 加入 /data/nginx/custom/http.conf，另需发布对应端口并调整证书路径。\n"+nginx
            :$$"""
            # Proxy Host: {{host}} → {{upstream.Scheme}} / {{upstream.Host}} / {{upstream.Port}}
            # 粘贴到 Advanced，避免为相同路径重复配置 Custom Locations。
            {{block}}
            """;
        var notes=new List<string>();
        if(insecure) notes.Add("警告：HTTP 的登录信息和会话在传输中没有加密。请给门户和代理站点配置 HTTPS。");
        if(tls)notes.Add("原生配置需要替换证书路径。NPM 常规站点选择匹配证书并开启 Force SSL。");
        if(protectedApp)notes.Add("确认 Nginx 有 auth_request 模块，门户信任该代理地址。限制直连后端，关闭静态缓存和其它优先匹配路径。仅信任 "+item.Header+" 中由代理写入的用户名。");
        if(protectedApp && baseURL!="")notes.Add("门户认证请求已包含 "+baseURL+" 前缀。应用回调仍使用 "+CallbackPath(id)+"，调整门户前缀后请重新生成并应用配置。");
        if(item.Mode=="oidc")notes.Add("应用自行处理 OIDC。请另行登记完整 HTTPS 登录回调。");
        if(prefix!="") notes.Add("同站点的多条路径合并进同一 server，确认后端支持 "+path+" 前缀。NPM 根路径应指向受控的默认站点，不要指回受保护服务。");
        if(extraPort)notes.Add("额外监听端口需映射到容器同一端口，并直接维护 NPM 自定义文件。Forward Port 只代表后端端口。");
        notes.Add("仅在互相信任的应用之间共用主机名。先检查 nginx -t，备份并应用，再测试登录和拒绝访问。");
        return new {nginx,npm,notes=string.Join("\n",notes)};
    }
}
