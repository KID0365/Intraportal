# Intraportal · 家庭内网门户

把 Jellyfin、家庭相册、文件服务和路由器放到同一张桌面上。家人只需记住一个门户地址，登录后就能进入已接好统一认证的应用。

**[快速部署](#快速部署)** · [功能介绍](#功能介绍) · [界面截图](#界面截图) · [接入现有服务](#接入现有服务) · [下载源码 ZIP](https://github.com/KID0365/Intraportal/archive/refs/heads/main.zip)

![Intraportal 分组桌面，切换影音与生活、文件与协作，或直接搜索应用](docs/screenshots/desktop.png)

## 功能介绍

| 功能 | 可以做什么 |
| --- | --- |
| 应用桌面 | 搜索应用或分组。一个应用可加入多个分组，切换到平铺时只显示一次。 |
| 个性化 | 管理员拖动设置默认顺序。家人可以分别保存个人排序、图标、皮肤和壁纸。 |
| 账号管理 | 按用户或用户组设置密码要求、图形验证码和到期日。管理员可在网页上管理账号。 |
| 访问控制 | 分别设置谁能看见入口、谁能访问服务。可向访客展示图标，打开时再要求登录。 |
| 统一登录 | 通过 OpenIddict 提供 OIDC 单点登录，或为独立运行的 Nginx 生成代理认证配置。 |
| 应用维护 | 在后台按分组筛选应用，搜索管理员专用备注，预览指定用户的有效权限。 |

Intraportal 使用 ASP.NET Core 10、Vue 3 和 SQLite。部署后无需单独运行 Node.js 或数据库服务。

## 快速部署

### 用 Docker Compose 在本机启动

准备好 Git、Docker 和 Compose v2。Windows 和 macOS 使用 Linux 容器。首次构建需要联网下载基础镜像和依赖。

```sh
git clone --branch main --depth 1 https://github.com/KID0365/Intraportal.git
cd Intraportal
docker compose build portal
docker compose up -d --no-build --pull never portal
```

也可以[下载源码 ZIP](https://github.com/KID0365/Intraportal/archive/refs/heads/main.zip)，解压后在含 `docker-compose.yml` 的目录执行最后两条命令。

### 创建首个管理员

1. 打开 [本机门户](http://127.0.0.1:8080/)。若页面暂时打不开，先查看[健康检查](http://127.0.0.1:8080/health)，正常时返回 `{"status":"ok"}`。
2. 打开部署目录下的 `config/setup-token.txt`，将一次性凭据填入初始化页面。也可以在本机终端执行 `docker compose exec portal cat /config/setup-token.txt` 读取。初始化成功后，凭据文件会自动删除。
3. 设置站点地址、时区和管理员账号。勾选“添加示例分组及应用”即可体验截图中的桌面。进入“管理后台 → 应用”，把 `example.com` 示例地址换成你的内网地址。

**让手机和家人访问**　默认只允许本机访问。复制 [.env.example](.env.example) 为 `.env`，把 `PORTAL_BIND` 改为宿主机的内网 IP，再执行 `docker compose up -d --no-build --pull never portal`。同一内网的设备即可通过该 IP 和配置的端口访问。使用 OIDC 时请配置固定的 HTTPS 地址。

### 群晖、离线设备和 Windows

| 目标设备 | 部署方式 |
| --- | --- |
| 群晖 DS1019+、其他 x86-64 NAS | 在联网电脑上构建 `linux/amd64` 镜像并导出 TAR，在 Container Manager 导入。将 `/config` 和 `/runtime` 分别挂载到两个可写目录。 |
| ARM64 NAS、Apple 芯片 Mac | 构建 `linux/arm64` 镜像。离线设备同样可通过 TAR 导入。 |
| 不使用 Docker 的 Windows 电脑 | 安装 .NET 10 SDK、Node.js 24、pnpm 11.25.0 和 PowerShell 7，从源码构建后运行 `start.cmd`。 |

本仓库提供源码和构建脚本，程序与镜像需自行构建。[部署指南](docs/部署与迁移.md)列出了镜像导出、群晖导入、端口映射及 Windows 编译命令。

## 界面截图

以下截图来自勾选示例应用的演示站点，手机视图用浏览器模拟。

**平铺桌面**　一次查看所有可见应用，拖动调整自己的常用顺序。

![平铺桌面展示影音、文件和笔记等九个应用入口](docs/screenshots/tiles.png)

**个人设置和手机桌面**　主页外观随账号保存，登录背景仅在当前浏览器记住。手机上可以横向切换分组。

<p>
  <img src="docs/screenshots/preferences.png" width="63%" alt="个人外观设置，选择皮肤、应用布局和背景显示方式">
  <img src="docs/screenshots/mobile.png" width="34%" alt="手机端的分组桌面和三列应用图标">
</p>

**应用管理**　按分组查看入口网址及认证方式，从同一行管理客户端或代理配置。

![应用后台展示文件管理、共享空间和家庭笔记的三种接入方式](docs/screenshots/apps.png)

## 接入现有服务

| 服务 | 接入方法 |
| --- | --- |
| 路由器、打印机等 | 选择“普通链接”。隐藏入口不会阻止用户通过原网址访问服务。 |
| Jellyfin | 安装兼容的社区 SSO 插件，登记 OIDC 客户端及回调地址。电视端可配合快速连接。 |
| FileBrowser Quantum | 使用内置 OIDC，填写门户签发者地址、客户端 ID 和密钥。 |
| 原版 File Browser | 由 Nginx 向门户验证身份，覆盖 `X-Remote-User` 并限制绕过代理直连后端。 |

门户不会代填第三方服务的密码。详见[认证接入与验证步骤](docs/认证接入.md)。OIDC 需要固定的 HTTPS 门户地址，Nginx 可以通过 HTTP 连接门户容器。生成的配置须由管理员在自己的反向代理上应用。

## 配置、日志与迁移

- 首次启动自动生成 `config/settings.json`，默认监听 HTTP 8080、挂载在根路径、不额外信任代理，日志默认关闭。参照[配置示例](deploy/settings.example.json)修改后重启。要排查问题，可将 `logLevel` 设为 `Error`，复现后运行 `docker compose logs --tail 100 portal`。
- 与其他服务共用域名时，可将 `baseURL` 设为 `/portal`，让 [Nginx](deploy/portal.nginx.conf) 保留前缀。站点地址只填协议、主机和端口。切换后请更新 OIDC 签发者、发现地址及代理认证配置，目标应用自己的回调地址按其实际路径填写。
- 换机前停止服务，完整复制 `config/`，其中包含数据库、密钥和上传图片。`runtime/` 可以重建。不要将实际配置、备份或初始化凭据提交到仓库。

[管理指南](docs/管理指南.md) · [部署与迁移](docs/部署与迁移.md) · [认证接入](docs/认证接入.md) · [需求说明](docs/需求说明.md) · [验收记录与待验证项](docs/验收记录.md) · [发布说明](CHANGELOG.md)

## 开发与测试

安装 .NET 10 SDK、Node.js 24 和 pnpm 11.25.0，在仓库根目录执行以下命令。

```sh
dotnet restore src/Portal --locked-mode
dotnet build src/Portal --no-restore
pnpm --dir src/Web install --frozen-lockfile
pnpm --dir src/Web run build
dotnet run --project tests/Policy
node tests/integration.mjs
node tests/Sso/smoke.mjs
node tests/settings.mjs src/Portal/bin/Debug/net10.0/Portal.dll src/Web/dist
```

本地开发时，分别在两个终端运行 `dotnet run --project src/Portal --no-launch-profile --urls http://127.0.0.1:5080` 和 `pnpm --dir src/Web run dev`，打开 Vite 提示的地址。要在 Windows 本机打包，使用 PowerShell 7 运行 `pwsh -File deploy/package.ps1`，再执行 `.\start.cmd`。

## 许可证

Copyright (c) 2026 KID0365

项目采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE)。第 2 条明确排除 Anthropic 及条款所列相关主体。复制和再分发时须保留许可声明及排除条款。该许可对使用主体有限制，区别于标准 MIT 许可。第三方依赖遵循[各自的许可证](docs/THIRD-PARTY-NOTICES.txt)。
