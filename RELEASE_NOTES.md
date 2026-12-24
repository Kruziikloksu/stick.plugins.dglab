# Stick Fight DG-LAB v0.2.5

- F10 → 事件与倍率中可按设备编辑死亡波形候选库，每次抽取 1–16 段，默认沿用两段设备预设。
- 可混选设备预设、自定义波形与游戏模板。工作台新建、改名和删除自动刷新，新增项需要手动勾选。
- 事件绑定与修改过的死亡模板继续优先，面板标明对应通道。随机波形按完整段限制在 300 秒内。

### 安装与使用

关闭游戏，将 `stick.plugins.dglab.dll` 放入 `StickFightTheGame/BepInEx/plugins/`，只保留一个版本。需要 Windows x64 和 BepInEx 5。旧配置可以继续使用。

打开 **F10 → 事件与倍率 → 编辑候选库**。在插件工作台保存新波形后，进入 **我的波形** 勾选即可，无需重启或绑定死亡事件。候选库为空时跳过随机输出。A、B 共用抽取顺序，分别应用自己的倍率。核对设备、通道和 App 上限后再启用输出，F9 停止并请求归零。

[对应源码](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.5) · [使用与构建说明](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.5/README.md) · [许可与安全说明](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.5/LICENSING.md)

DLL 的 SHA-256 为 `2808b3ca2110640b57261fce2aa093ec973de7c5970442554c94cddf655255b2`。已通过游戏 Mono 和模拟 App 测试，尚未在实际游戏界面和设备上验证。

# Stick Fight DG-LAB v0.2.4

插件通过 wave-projects.json 向通用工作台注册 12 个模板和 10 个事件。本次更新修正了波形工作台的 Opossum 和 Leoprage Wand 名称。内置自研服务由插件明确指定波形路径，独立服务使用自己的数据目录。

[下载 Windows x64 发布包](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/releases/tag/v0.2.4) · [对应源码](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.4) · [使用与构建说明](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.4/README.md)

1. 关闭游戏，直接将 stick.plugins.dglab.dll 放到 StickFightTheGame/BepInEx/plugins/，保留一个版本即可。需要 BepInEx 5。
2. F10 打开面板，默认 Official / V4，TCP 24800。核对设备、通道和 App 上限后手动启用。F9 停止并请求清除和归零。
3. 自包含 DLL 已带官方 SDK、Bun 中转和自研中转，支持原生 C# 直连与外部服务。退出游戏时清理插件创建的中转进程。

本版支持独立配置各事件的 A/B 通道、游戏内热加载波形和 64 个 SDK 预设。回执按通道队列计算等待时间，静音、超时或队满不会自动关闭开关。短暂通信异常后只向原绑定发送新事件，换绑需要确认。

DLL 的 SHA-256 为 `58DDA045C5C5354F55415EBD46497CFC6B41B2FCB4C9B5358FF409FFDB7DCEF0`。

插件自有代码使用 AGPL-3.0，内置中转服务及 SDK 使用 GPL-3.0。请先阅读[商用、源码及设备安全说明](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/src/tag/v0.2.4/LICENSING.md)。第三方项目，已通过游戏 Mono 和模拟 App 测试，未进行实机验证。
