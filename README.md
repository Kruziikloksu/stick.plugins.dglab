# Stick Fight DG-LAB 0.2.5

[Gitea 下载](https://git.monblog.top/Stick_Mods/stick.plugins.dglab/releases/latest) · [GitHub 下载](https://github.com/Kruziikloksu/stick.plugins.dglab/releases/latest) · [更新说明](RELEASE_NOTES.md) · [许可、商用与安全](LICENSING.md) · [配套服务](https://github.com/Kruziikloksu/simple-custom-dg-lab-server/releases/tag/v2.0.0)

> Windows x64 · BepInEx 5 · F10 设置 · F9 停止并请求归零。官方模式、原生直连和内置自研服务均无需另行下载 EXE。旧配置继续生效，升级后请核对协议、端口和通道。

《Stick Fight: The Game》的第三方 BepInEx 插件，适配 Windows x64。保留受伤、死亡、近战、射击、跳跃、格挡、投掷、拾取和击杀等本地玩家事件。各事件系数、总倍率、清除选项、随机死亡预设和测试按钮均在 F10 面板内。

## 安装和使用

1. 安装好 BepInEx 5 后，关闭游戏，将 **stick.plugins.dglab.dll** 复制到 `StickFightTheGame/BepInEx/plugins/`。只保留一个版本的插件。无需单独安装 Bun、Node、Python、SDK 或服务 EXE。
2. 手机与电脑连接同一可信局域网，打开游戏按 F10。默认选择 **Official** 和 **V4**。点 **Start**，首次启动需等待后台释放和校验。手机使用 DG-LAB App 的 Socket 控制扫码。首次使用前请先阅读[官方安全说明](https://github.com/dungeonlab-open/.github/blob/main/DG-LAB_LICENSE_CN.md)和[郊狼安全须知](https://github.com/dungeonlab-open/dglab-bluetooth-protocol/blob/main/safety-notices/coyote.md)。
3. 核对设备名称、A/B 当前值和上限。有多台输出设备时可在未启用输出时点 **Next device**。V4 已扫码但未出现设备时，确认 App 已连接设备并点 **Sync**。未上报的值显示为 `?`。
4. 经佩戴者同意并在 App 端设好上限后，才点 **Enable output**。先在未佩戴状态核对绑定、停止和断线行为。连接短暂中断时保留开关并暂停发送，恢复同一绑定后只处理新事件。更换绑定或设备后在连接页确认目标，手动停止后需重新启用。游戏事件不会自动提高通道强度。
5. **F9 或 STOP** 关闭游戏事件输出，丢弃等待中的事件，并尝试清除两通道任务、归零。**Clear** 仅清任务。网络中断时无法保证停止指令送达，如有异常请立即在 App 或设备上停止。F10 只切换面板显示。
6. 点 **Disconnect** 后可以换协议和模式。退出游戏时插件会关闭自己创建的服务，保留解包文件以供下次使用。外部已有的服务由其启动者维护。

## 设备与独立通道

- V4 支持郊狼 2.0 / 3.0、负鼠、豹走棒。负鼠按 App 上报的配件状态跳过未接入通道。豹走棒只使用 A，相对调节步长为 10。灵猫显示同一 App 首台在线传感器的压力，不参与输出。V3 使用旧版双通道接口，无设备类型识别。
- V4 连接页显示 App 已静音的通道。游戏和手动测试都会跳过该通道，另一通道仍按事件设置发送。全部静音时保留开关并跳过波形。解除静音后请在连接页确认通道，插件不会补发跳过的波形。清除、降低强度和归零仍可用。外部服务请同步更新到支持 `mutedMask` 的版本。
- V4 的波形回执在 App 结束任务后返回。每条波形独立等待，默认按本通道未完成的前序波形加本次波形的总时长预留 10% 播放误差，再加 8 秒回执缓冲。新事件不会延长旧任务的期限。清除或替换后旧波形的迟到回执不影响新任务。App 拒绝或未收到任务回执时只记录错误，不重发、不归零、不关闭开关。每个通道最多等待 128 条波形回执，队满时跳过新追加波形并记录，另一通道以及替换、清除、归零仍可使用。V4 中转模式每秒最多发送 100 条普通波形请求，立即替换可用到 108 条，为急停和心跳保留余量。超出时仅跳过当前请求。需要中止排队时按 F9。
- 在 **事件与倍率** 中逐项开关 A/B 并设置各自倍率。首次升级时保留原倍率作为 A，将原值复制给 B。关闭或设为 0 会跳过该通道，此设置只影响后续事件。手动强度调节也按通道分开，App 未上报当前值或上限时请在 App 中完成上调。
- 在波形工作台可把“射击”的 A 设为“气泡”，保存后再给 B 选择“呼吸”并保存。原先未区分通道的波形绑定会继续作用于两路。死亡候选库按设备分别保存，默认抽取该设备的官方预设。
- 模板编号保持稳定。郊狼 24 个为 preset-0 到 preset-23，负鼠和豹走棒各 20 个，分别为 ovc-0 到 ovc-19、panther-0 到 panther-19。

## 游戏面板和事件

F10 面板按连接、事件、测试与记录分为三个页签，支持中英文。配置改动会延迟写入，重启后保留。测试按钮会向当前设备发送真实波形，测试次数不计入游戏事件次数。连接时可以同步设备、查看两通道状态和切换目标。切换本地玩家或目标设备前先禁用输出。

事件按实际结果判断。仅处理本机控制的非 AI 玩家，可选择全部本地玩家或 P1–P4。受伤按实际扣血量计算，致命伤交给死亡事件。自动或延迟射击在实际开火时触发，同一插件的射击触发间隔至少 100 ms。空投、丢弃武器、冷却中的攻击、网络同步和复活替换不会直接视作有效动作。总倍率和各事件倍率作用于帧内强度，任一倍率为 0 时禁用对应输出。

### 死亡波形候选库

在 **F10 → 事件与倍率 → 死亡时随机抽取波形** 中，用减号和加号设置每次抽取的段数（1–16，默认 2）。打开 **编辑候选库**，为郊狼、负鼠、豹走棒分别配置段数和候选项。离线也可编辑。切换编辑对象不会切换输出设备，实际抽取跟随当前设备，V3 使用郊狼配置。

- 可混选**设备预设、我的波形、游戏模板**。高亮项参与抽取，支持整类全选、清空和还原当前设备默认设置。每段独立等概率抽取，允许重复。两通道共享抽取顺序，分别使用各自的倍率。
- 在插件工作台保存新波形后，**我的波形** 自动刷新。新建项显示在最前，默认未勾选。要让它参与随机抽取，只需保存后在这里选中，无需在工作台绑定死亡事件。改名保留选择，编辑从下一次触发起生效，删除后自动从列表移除。
- 工作台固定绑定和改过的死亡模板优先，面板会显示受影响的通道。想恢复随机播放，请解除该通道的死亡绑定，并在需要时恢复死亡模板。候选库为空时跳过随机输出，固定绑定仍生效。关闭随机开关后，未绑定且没有覆盖模板的通道使用原版死亡波形。

## 波形工作台

插件通过 [wave-projects.json](wave-projects.json) 为通用工作台注册 Stick Fight 项目，提供 12 个模板、10 个事件以及对应的编辑参数。插件内的本地编辑器与 Bundled 中转都读取这一份配置，保留原有 `game-*` 模板 ID 与事件绑定。配置与用户的编辑记录分开，恢复模板不会改动项目配置。

若希望独立服务也加载本项目，请把该配置放在服务波形文件旁，或将 `DGLAB_WAVE_PROJECTS` 设置为该文件的绝对路径。如需沿用同一波形库，再通过 `DGLAB_WAVE_FILE` 指定波形文件。独立服务默认只提供 64 个设备预设。

1. 打开 **F10 → 事件与倍率 → 打开波形工作台**。插件按需在回环地址开一个临时端口，用系统浏览器打开编辑器。所有连接模式均可用。无需先启动连接或另行安装服务。关闭游戏后该页面失效，请勿分享含临时凭据的地址。
2. 可新建波形，修改 64 个官方波形和 12 个游戏模板，或导入官方 SDK 波形、旧版 `Dungeonlab+pulse:` 文本、十六进制帧数组和工作台 JSON。完整波形预览中，绿色表示强度，橙色表示对数刻度的频率趋势，线越高频率越高。休息和补齐处以绿色强度为准。预览不会发送设备指令。拖动锚点或输入参数，右键释放锚点。默认导出 [dglab-kit 的 Pulse 对象](https://github.com/dungeonlab-open/dglab-kit/blob/main/README_CN.md)，含 label.cn、label.en 和 raw，支持重新导入。切换为工作台项目还能保留小节与锚点，也可以只导出帧数组。
3. 选择 A+B、仅 A 或仅 B，再点击游戏事件按钮指定绑定，再点 **保存并应用**。再次点击已选的事件可恢复默认选择逻辑。保存仅影响后续事件，仍需启用游戏输出。工作台直接保存的修改立即可用，从其他进程写入的变动约每 0.6 秒检查一次。发现损坏文件时插件保留上一次有效数据，并记录错误。
4. 手动绑定优先，其次使用已修改的对应游戏模板，最后使用原游戏事件的动态生成逻辑。受伤有轻伤、20 HP 和 45 HP 三档模板，绑定“受伤”会统一覆盖三档。修改或绑定死亡模板会优先于随机死亡选项。随机死亡使用本地波形的最新版本，累计时长不超过 300 秒，下一段若会超限就结束抽取，保留之前的完整段。自定义波形按事件有效强度等比缩放，保留各采样点的频率和零值。

插件波形库默认位于 `%LOCALAPPDATA%/StickFightDG/waves.json`。Bundled 模式会把该文件的绝对路径传给子进程。独立启动的自研服务使用自己的 `%LOCALAPPDATA%/simple-custom-dg-lab-server/waves.json`，不会自行读取插件目录。需要共用时，为两个进程设置指向同一文件的 `DGLAB_WAVE_FILE`。External 不会自动同步文件，插件将本地编译好的帧直接发送给服务。

多个编辑窗口并发保存时会检查版本，出现冲突请导出副本再刷新。每个文件最多 128 个自定义或覆盖条目，最大 4 MiB。界面使用[官方波形说明](https://www.dungeon-lab.cn/instructions-cn.html)的 1–3 个小节、完整脉冲元和四种渐变，另支持逐点频率。旧版 .pulse 仅作为兼容输入。16 个历史预设转换出的 693 帧与官方 SDK 的同名条目完全一致，未公开的其他滑条档位与倍速仍按兼容方式处理。高低频平衡仍由 App 管理。

## 模式

| 顺序 | 选项 | 实际运行方式 |
| --- | --- | --- |
| 1 | Official（默认） | 内置官方 WebSocket Server 与 TypeScript SDK，由同一个 Bun 子进程运行，另有只监听回环地址的 Mod 接口。每次启动运行选定的一个协议。 |
| 2 | Direct | 游戏进程内的 C# WebSocket 监听器。仅接受一个 App，可从该 App 选择一台输出设备。不会启动或释放 EXE。 |
| 3 | Bundled | 内置自研 FastAPI 中转服务。同时监听 V3 和 V4，面板只控制当前选定协议与设备。 |
| 4 | External | 连接已启动的新版 [simple-custom-dg-lab-server](https://github.com/Kruziikloksu/simple-custom-dg-lab-server) HTTP 接口。 |

默认手动启动。可在 `BepInEx/config/stick.plugins.dglab.cfg` 设置 `AutoStartServer`。该选项只启动连接，输出仍须手动启用。首次默认模式为 Official，之后会记住选项。插件是第三方项目，Official 表示使用的上游组件，不代表官方认证。

- **V4** 提供按通道手动调节与归零，步长随设备类型变化。按[协议](https://github.com/dungeonlab-open/dglab-kit/blob/main/README_CN.md)固定强度只能设为 0。正向调整要求已收到当前值与上限。波形使用 100 ms 帧，优先波形使用立即替换。
- **V3** 保留 A/B 固定目标，拖动滑条后点 Apply 才会发送。原来保存的目标可能较高，请先检查。旧 App 扫描失败时可在启动前勾选 **Legacy V3 QR format**。Official 通过 SDK 的 send 发送精确时长的原始波形，保留短于一秒的游戏事件。
- **网络配置**默认使用 TCP 24800，防火墙仅对可信专用网络放行。面板在二维码旁显示实际公布的主机和端口。多网卡时可指定 `Connection.DirectHost`，填电脑局域网 IPv4。自动选址优先考虑 192.168.x.x、10.x.x.x 和 172.16–31.x.x。修改端口后重新启动连接并重新扫码。已有配置的 ServicePort 优先于新版默认值。Bundled 可用 `ServerDirectory/config.toml` 中的 `PUBLIC_WS_URL` 设置，端口由插件 `ServicePort` 决定。External 使用 `ServiceHost` 和 `ServicePort`，默认回环地址。使用认证时客户端与服务需设置相同的环境变量 `DGLAB_HTTP_TOKEN`，请勿在不可信网络上以明文传输。
- **内置服务**默认释放到 `BepInEx/plugins/stick.plugins.dglab.server/<文件哈希前缀>/`，已有 config.toml 会保留。通过独立的标准输入管道感知游戏退出，两个内置服务均使用每次启动随机生成的 HTTP 令牌。Official 若连续约 30 秒收不到插件轮询也会退出。切换模式前先断开，避免占用同一端口。
- **请勿公开二维码或广播带配对地址的屏幕。** V4 支持郊狼、负鼠和豹走棒输出，实际动作以设备和 App 状态为准。仅限满足当地年龄要求的成年人在明确同意下使用。

## 构建与验证

仓库内包含编译好的两份服务资源。使用 .NET SDK 执行 `dotnet restore` 和 `dotnet build -c Release -t:Rebuild`，单文件输出到 `bin/Release/net35/stick.plugins.dglab.dll`。如需重建官方程序，先按 [official/README.md](official/README.md) 操作。自研服务由 [v2.0.0 的 build.ps1](https://github.com/Kruziikloksu/simple-custom-dg-lab-server/blob/v2.0.0/build.ps1) 生成，更新 `deps/dg-lab-server/simple-custom-dg-lab-server.exe` 后重建 DLL。同时将自研仓库的 `src/editor/index.html`、`src/editor/defaults.json` 同步至 `deps/dg-lab-server/`。同步的是独立工作台和设备库，游戏模板由插件自己的配置提供。64 个官方条目共 1,653 帧，均已与 dglab-kit 1.0.8 比对。

Windows 下安装 Python 3.11+ 和 websockets 15+ 后运行 `python tests/smoke.py`。测试用独立宿主加载成品 DLL 和模拟 App，覆盖三种本地模式的两套协议、状态增量、任务清理、重连、退出和子进程回收。测试也覆盖工作台访问、覆盖保存、冲突检测、校验与热加载。可以另行检查事件规则与游戏程序集挂钩。

```powershell
& "$env:WINDIR/Microsoft.NET/Framework/v4.0.30319/csc.exe" /nologo /out:obj/GameChecks.exe tests/GameChecks.cs EventRules.cs
./obj/GameChecks.exe
```

0.2.1 修复了 Unity 在 Awake 前解析波形库类型以及游戏 Mono 缺少部分 System.ComponentModel 类型导致的加载错误。内嵌的 StickDg.Json 使用 Json.NET 13.0.3 源码和适配旧 Mono 的功能集，可运行 `./deps/json/build.ps1` 重新生成。不要替换为普通 net35 版 Newtonsoft.Json。

Windows 上使用 64 位 Python 并安装 websockets 后，可以运行 `./tests/mono.ps1 -GameDir '游戏根目录'`，用游戏的 mono.dll、Managed 和 BepInEx/core 真实程序集测试类型加载、二维码、编辑器、游戏挂钩及连接。测试从构建目录读取插件，使用独立临时配置。

这些测试没有启动游戏，不验证实际设备或 Unity 渲染。

## 仓库同步

[Gitea](https://git.monblog.top/Stick_Mods/stick.plugins.dglab) 为主仓库，[GitHub](https://github.com/Kruziikloksu/stick.plugins.dglab) 提供代码和发布镜像。请在主仓库提交变更和发布版本。GitHub Actions 每半小时检查一次，也可[手动运行同步](https://github.com/Kruziikloksu/stick.plugins.dglab/actions/workflows/sync-gitea.yml)。

同步只快进分支、添加标签并复制已发布的版本和附件，不会删除 GitHub 独有的分支或标签。若出现分叉、移动已有标签或修改工作流，请由维护者核对两边的提交后推送。

有两边写权限的维护者还可以在新克隆的 Gitea 仓库中配置即时双推。先用 `git remote -v` 确认 `origin` 指向 Gitea，且尚未单独配置推送地址。以下命令只需在每个工作副本执行一次。

```sh
git remote set-url --add --push origin ssh://git@git.monblog.top:2222/Stick_Mods/stick.plugins.dglab.git
git remote set-url --add --push origin git@github.com:Kruziikloksu/stick.plugins.dglab.git
git remote get-url --push --all origin
```

之后执行 `git push origin main` 会依次推送到两边。两次推送独立执行，若其中一次失败，请核对两个远端的状态。发布附件仍由同步任务复制。

## 许可与商业使用

插件自有代码采用 [AGPL-3.0](LICENSE)，内置中转、SDK 与 SDK 波形采用 [GPL-3.0](official/upstream/LICENSE)。按各组件许可可用于免费或收费产品。发布或提供网络服务前，请查阅[各组件对应源码、商用条件、隐私和设备安全须知](LICENSING.md)和 [DG-LAB 官方说明](https://github.com/dungeonlab-open/.github/blob/main/DG-LAB_LICENSE_CN.md)。其他来源与许可见 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)、[官方组件说明](official/README.md)。
