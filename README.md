# Intraportal · 家庭内网门户

把影音、文件、路由器和其他常用服务放在同一张桌面上。家人登录门户后，可以直接进入已接好统一认证的应用。只支持本地密码的服务也能作为普通链接加入，登录仍由该服务处理。

**[1.4.1](CHANGELOG.md)** 新增管理员专用的应用备注，支持多行和搜索。已有站点升级前，请停机备份整个 `config/` 目录，再按[升级与回退指南](docs/部署与迁移.md)操作。

本仓库公开源码、测试、构建脚本、部署示例和中文文档，不提供预编译程序或镜像。后端使用 ASP.NET Core 10、OpenIddict 和 SQLite，前端使用 Vue 3 和 TypeScript。部署后无需另外运行 Node.js 或数据库服务。

## 可以做什么

- **整理桌面**　一个应用可加入多个分组。分组视图切换不同入口，平铺视图自动去重。管理员拖动调整默认顺序，用户可以单独保存自己的顺序、图标、皮肤和壁纸。
- **管理账号**　按用户或用户组设定密码策略、图形验证码、有效期和权限。可以让访客看到入口，同时要求登录后才能进入受保护的服务。
- **统一登录**　为支持 OIDC 的应用提供登录服务，也可为独立运行的 Nginx 生成代理认证配置。门户不会保存或代填第三方应用的密码。

## 选择部署方式

| 设备 | 建议方式 |
| --- | --- |
| Windows、macOS、Linux，已有 Docker | 按下方命令在本机构建并运行 Linux 容器 |
| 群晖 DS1019+、其他 x86-64 NAS | 在联网电脑构建 `linux/amd64` 镜像，导出后用 Container Manager 导入 |
| ARM64 NAS、Apple 芯片 Mac | 构建 `linux/arm64` 镜像。离线导入步骤见[部署与迁移](docs/部署与迁移.md)第 1 节 |
| Windows，不使用 Docker | 按[本机编译步骤](docs/部署与迁移.md)构建，再运行 `start.cmd` |

### 使用 Docker Compose 启动

安装 Docker 和 Compose v2。首次构建需要联网下载基础镜像和依赖。也可以下载 [v1.4.1 源码](https://github.com/KID0365/Intraportal/tree/v1.4.1)，解压后在源码根目录执行最后两条命令。

```sh
git clone --branch v1.4.1 --depth 1 https://github.com/KID0365/Intraportal.git
cd Intraportal
docker compose build portal
docker compose up -d --no-build --pull never portal
```

打开 [http://127.0.0.1:8080/](http://127.0.0.1:8080/)，或访问 [健康检查](http://127.0.0.1:8080/health)。默认仅本机可访问。要让其他设备直连，请复制 [.env.example](.env.example) 为 `.env`，将 `PORTAL_BIND` 改为宿主机的内网 IP，按需修改 `PORTAL_PORT`，再执行上面的 `docker compose up` 命令。

### 首次初始化

1. 从挂载目录的 `config/setup-token.txt` 读取一次性凭据。初始化成功后，该文件会自动删除。
2. 在网页上填写凭据，设置站点名称、访问地址和时区，创建首个管理员。可勾选“添加示例分组及应用”，再将示例中的 `example.com` 替换为实际地址。
3. 在“管理后台 → 应用分组”创建分组，再到“应用”填写名称、入口网址和认证方式。用“权限预览”核对家人和访客的权限。

## 接入现有服务

| 服务 | 接入方法 |
| --- | --- |
| 路由器、打印机等 | 选择“普通链接”。隐藏入口不会阻止用户通过原网址访问服务。 |
| Jellyfin | 安装兼容的社区 SSO 插件，登记 OIDC 客户端及回调地址。电视端可配合快速连接。 |
| FileBrowser Quantum | 使用内置 OIDC，填写门户签发者地址、客户端 ID 和密钥。 |
| 原版 File Browser | 由 Nginx 向门户验证身份，覆盖 `X-Remote-User` 并限制绕过代理直连后端。 |

详见[认证接入与验证步骤](docs/认证接入.md)。OIDC 需要固定的 HTTPS 门户地址，Nginx 可以通过 HTTP 连接门户容器。生成的配置须由管理员在自己的反向代理上应用。

## 配置、日志与迁移

- 首次启动自动生成 `config/settings.json`，默认监听 HTTP 8080、挂载在根路径、不额外信任代理，日志默认关闭。参照[配置示例](deploy/settings.example.json)修改后重启。要排查问题，可将 `logLevel` 设为 `Error`，复现后运行 `docker compose logs --tail 100 portal`。
- 与其他服务共用域名时，可将 `baseURL` 设为 `/portal`，让 [Nginx](deploy/portal.nginx.conf) 保留前缀。站点地址只填协议、主机和端口。切换后请更新 OIDC 签发者、发现地址及代理认证配置，目标应用自己的回调地址按其实际路径填写。
- 换机前停止服务，完整复制 `config/`，其中包含数据库、密钥和上传图片。`runtime/` 可以重建。不要将实际配置、备份或初始化凭据提交到仓库。

[管理指南](docs/管理指南.md) · [部署与迁移](docs/部署与迁移.md) · [认证接入](docs/认证接入.md) · [需求说明](docs/需求说明.md) · [验收记录与待验证项](docs/验收记录.md) · [更新记录](CHANGELOG.md)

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
