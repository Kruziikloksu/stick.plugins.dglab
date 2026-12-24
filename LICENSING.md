# Stick Fight DG-LAB 的许可与分发

Copyright © 2025–2026 Kruziikloksu

本版重构游戏事件和连接管理，新增 V4 适配层、通道独立设置和可视化编辑器。插件自有代码继续采用 [GNU AGPL 第 3 版](LICENSE)。对外提供修改版的网络交互服务时，请遵守该许可证第 13 条的源码提供要求。内置服务与第三方库保留各自的许可。具体条款和担保限制以原文为准。

| 组件 | 许可及对应源码 |
| --- | --- |
| 游戏插件 | [v0.2.5 源码与测试](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.5)，AGPL-3.0。按 README 的构建步骤生成 DLL |
| 官方中转、SDK 及本项目适配层 | [官方 WebSocket 服务端](https://github.com/dungeonlab-open/dglab-websocket-server/tree/12a5e8fc5840cd9c344358e1c90b21a6fbdc4f36)、[dglab-kit 1.0.8](https://www.npmjs.com/package/dglab-kit/v/1.0.8) 和 [bridge.ts](official/bridge.ts) 使用 [GPL-3.0](official/upstream/LICENSE)。上游服务文件原样保留，适配代码及依赖锁定见 [官方组件说明](official/README.md) |
| 自研中转、编辑器和波形库 | [simple-custom-dg-lab-server v2.0.0](https://github.com/Kruziikloksu/simple-custom-dg-lab-server/tree/v2.0.0)，[GPL-3.0](https://github.com/Kruziikloksu/simple-custom-dg-lab-server/blob/v2.0.0/LICENSING.md)。保留旧版 MIT 版权声明。SDK 预设重新分组并保留原始标签和帧数据 |
| 其他依赖 | [Json.NET、QRCoder 和 eventemitter3 等声明](THIRD_PARTY_NOTICES.txt)，[Bun 及其依赖](official/BUN-LICENSE.md)。编译使用的游戏、Unity、BepInEx 等引用库不因本项目而获得新的授权 |

发布的单文件 DLL 中包含两个独立启动的中转程序。请随再分发版本保留各组件许可和对应源码获取方式。自研服务的构建脚本和编辑器生成工具位于上表所列服务版本中。

## 商用、署名与安全

两个项目均由 Kruziikloksu 独立维护。设备名称只用于说明兼容性。DG-LAB 没有开发、运营、认证或推荐本项目，也未授予使用其商标、Logo 或其他品牌素材的权利。

根据 [DG-LAB 开放协议与开源项目商用及安全说明](https://github.com/dungeonlab-open/.github/blob/main/DG-LAB_LICENSE_CN.md)，在遵守适用法律和各项许可证的前提下，可以用于免费或收费产品及服务。使用该说明覆盖的公开资料与代码，无需另向 DG-LAB 申请商用许可、支付授权费或分成。再分发时请保留适用的署名、许可证及修改声明，按相应许可证提供完整对应源码与构建方法。第三方素材和游戏本体仍受各自条款约束。

协议参考自 [DG-LAB 蓝牙协议文档](https://github.com/dungeonlab-open/dglab-bluetooth-protocol)，作者为 DG-LAB / dungeonlab-open，许可为 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。本项目以自己的代码和说明实现通道映射、波形编辑和格式转换。SDK 和官方 WebSocket 服务端另按 GPL-3.0 分发。

### 使用前阅读

- 请先查阅适用设备的官方安全须知，包括禁用人群、禁用部位、配件和停止方法。[郊狼](https://github.com/dungeonlab-open/dglab-bluetooth-protocol/blob/main/safety-notices/coyote.md) · [负鼠](https://github.com/dungeonlab-open/dglab-bluetooth-protocol/blob/main/safety-notices/opossum.md) · [豹走棒](https://github.com/dungeonlab-open/dglab-bluetooth-protocol/blob/main/safety-notices/leoprage-wand.md) · [灵猫](https://github.com/dungeonlab-open/dglab-bluetooth-protocol/blob/main/safety-notices/civet.md)
- 仅供符合当地年龄要求的成年人在清醒且明确自愿的情况下使用。由佩戴者决定上限、保留随时撤回同意和停止的能力。先在未佩戴时验证绑定、通道与停止操作。出现异常或不适，立即在 App 或设备上停止。断网时远程停止可能无法送达。
- 配对地址、二维码、控制令牌和设备状态属于敏感信息。仅在可信网络使用，避免公开转发或录屏泄露。反馈问题请先移除凭据与设备标识，安全问题请私下报告给维护者。

### 本地数据与停止方式

插件读取本地玩家事件、设备与通道状态，在本机保存配置和波形，运行日志可包含局域网地址与设备类型。中转模式会向所选服务发送波形及控制请求，External 模式由外部服务运营者处理相关数据。请确认服务可信并限制配置和日志访问。

F9 停止游戏事件发送并请求清除任务、归零。隐藏面板不会停止输出。任务超时、队满或 App 拒绝只记录日志，已经进入 App 队列的任务仍可能执行。
