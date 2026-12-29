# Intraportal 发布说明

[主分支](https://github.com/KID0365/Intraportal/tree/main)提供完整项目源码，包含后端、网页、测试、部署示例和中文文档。可直接[下载源码 ZIP](https://github.com/KID0365/Intraportal/archive/refs/heads/main.zip)。

## 使用前准备

- **构建**　仓库不提供预编译程序、容器镜像或预设账号。请按[部署指南](docs/部署与迁移.md)选择 Docker、群晖或 Windows 本机运行方式。离线设备可导入在联网电脑上构建的镜像。
- **初始化**　首次启动后，使用部署目录下 `config/setup-token.txt` 中的一次性凭据创建管理员。示例应用使用占位地址，请按[管理指南](docs/管理指南.md)填写实际入口。
- **统一登录**　接入 Jellyfin、File Browser 或 FileBrowser Quantum 前，先确认目标服务支持的认证方式。参阅[认证接入](docs/认证接入.md)和[验证范围](docs/验收记录.md)。

## 许可

项目代码及文档采用 [MITNC-1.0](LICENSE)，第 2 条明确排除 Anthropic 及条款所列相关主体。第三方组件的授权见[第三方许可与声明](docs/THIRD-PARTY-NOTICES.txt)。
