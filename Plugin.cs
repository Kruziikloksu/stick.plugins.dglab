using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using Steamworks;
using HarmonyLib;

namespace stick.plugins.tmpl;

/// <summary>
/// 玩家管理器插件主类
/// 提供大厅信息显示、玩家记录、黑名单管理等功能
/// </summary>
[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
[BepInProcess("StickFight.exe")]
public class Tmpl : BaseUnityPlugin
{
    #region 配置项

    /// <summary>
    /// 是否屏蔽来自其他玩家的踢出请求
    /// </summary>
    private static ConfigEntry<bool> _blockKicks;

    /// <summary>
    /// 大厅信息开关快捷键
    /// </summary>
    private static ConfigEntry<KeyCode> _lobbyInfoToggleKeyCode;

    #endregion


    #region 生命周期方法

    private void Awake()
    {
        InitializeConfiguration();
        ApplyPatches();
    }

    private void Update()
    {
        HandleInput();
    }

    private void OnGUI()
    {
        if (PlayerManagerGUI.ShowLobbyInfo)
        {
            PlayerManagerGUI.DrawLobbyInfoGUI();
        }
    }

    #endregion

    #region 私有方法

    /// <summary>
    /// 初始化配置项
    /// </summary>
    private void InitializeConfiguration()
    {
        _blockKicks = Config.Bind(
            "General",
            "BlockKicks",
            true,
            "是否屏蔽来自其他玩家的踢出请求"
        );

        _lobbyInfoToggleKeyCode = Config.Bind(
            "LobbyInfo",
            "ToggleKeyCode",
            KeyCode.F2,
            "Lobby信息开关快捷键"
        );
    }

    /// <summary>
    /// 应用Harmony补丁
    /// </summary>
    private void ApplyPatches()
    {
        if (_blockKicks.Value)
        {
            Harmony.CreateAndPatchAll(typeof(IgnoreKick));
        }
    }

    /// <summary>
    /// 处理输入
    /// </summary>
    private void HandleInput()
    {
        if (Input.GetKeyDown(_lobbyInfoToggleKeyCode.Value))
        {
            ToggleLobbyInfoGUI();
        }
    }

    #endregion

    #region 公共方法


    #endregion
}
