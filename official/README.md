# 官方组件构建

- [dungeonlab-open/dglab-websocket-server](https://github.com/dungeonlab-open/dglab-websocket-server/tree/12a5e8fc5840cd9c344358e1c90b21a6fbdc4f36) 的 V3、V4 服务端与许可证原文件在 upstream/。
- [dglab-kit](https://github.com/dungeonlab-open/dglab-kit) 1.0.8 来自 npm。package-lock.json 固定依赖。服务端、SDK 及本目录 bridge.ts 使用 [GPL-3.0](upstream/LICENSE)。
- 构建运行时为 [Bun Windows x64 1.5.0](https://github.com/oven-sh/bun/tree/bun-v1.5.0)，相关声明见 [BUN-LICENSE.md](BUN-LICENSE.md)。

Windows x64 安装 Node.js、npm 和 PowerShell 7 后，在插件根目录运行 `./official/build.ps1`。脚本还原依赖并执行严格类型检查，使用 Bun 将选定协议的启动逻辑、两套上游服务和 SDK 编译到 obj/dglab-official.exe，然后生成压缩资源和 SHA-256 摘要。最后执行 `dotnet build -c Release` 将资源嵌入 Mod。

程序由 ManagedRelay 启动。官方 WebSocket 在 ServicePort 上接受 App，SDK 作为控制端连接本机 WebSocket。bridge.ts 适配游戏的状态查询、强度、波形和停止命令，管理绑定标识。控制用的 HTTP 端口仅监听回环地址，令牌通过子进程环境传递，避免在命令行暴露。每次只启动一种协议，切换协议需断开重启。
