# Stick Fight DG-LAB

《Stick Fight: The Game》的 BepInEx 插件。根据本地主控玩家的受伤、死亡、攻击、射击、跳跃、投掷、拾取、击杀和攻击被格挡等行为，向 DG-LAB APP 发送脉冲波形。

## 功能

- F10 打开插件面板。
- 面板内启动/停止内置 DG-LAB 转发服务。
- 显示二维码，用于 APP 扫码绑定。
- 可调整 APP 当前强度、总倍率和各行为强度系数。
- 提供测试按钮，方便调试各类波形。

## 构建

```powershell
dotnet restore
dotnet build -c Release
```

输出：

```text
bin/Release/net35/stick.plugins.dglab.dll
```

## 安装

复制插件 DLL 到：

```text
StickFightTheGame/BepInEx/plugins/stick.plugins.dglab.dll
```

复制内置服务到：

```text
StickFightTheGame/BepInEx/plugins/stick.plugins.dglab.server/
```

服务文件在仓库内：

```text
deps/dg-lab-server/
```

## 使用

1. 启动游戏。
2. 按 F10 打开面板。
3. 点击 `Start Service`。
4. 点击 `Refresh QR` 并用 APP 扫码。
5. 等待约30s后点击 `Apply APP Strength`。

