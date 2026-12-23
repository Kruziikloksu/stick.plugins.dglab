using System.IO;
using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace StickPluginsDgLab
{
    [BepInPlugin("stick.plugins.dglab", "Stick Fight DG-LAB", "0.2.4")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance { get; private set; }

        private Harmony harmony;
        private Rect windowRect = new Rect(18f, 18f, 570f, 620f);
        private Vector2 settingsScroll;
        private Texture2D qrTexture;
        private bool showGui = true;
        private string status = "Choose connection and press Start";
        private readonly object mainThreadQueueLock = new object();
        private readonly Queue<Action> mainThreadQueue = new Queue<Action>();
        private readonly List<string> logs = new List<string>();

        private ConfigEntry<bool> enabledConfig;
        private ConfigEntry<KeyboardShortcut> toggleGuiKeyConfig;
        private ConfigEntry<string> serverDirConfig;
        private ConfigEntry<bool> legacyV3Qr;
        private ConfigEntry<string> directHostConfig, modeConfig, protocolConfig;
        private ConfigEntry<KeyboardShortcut> stopKey;
        private ConfigEntry<bool> autoStartServerConfig;
        private ConfigEntry<string> serviceHostConfig;
        private ConfigEntry<int> servicePortConfig;
        private ConfigEntry<float> intensityScaleConfig;
        private ConfigEntry<int> maxStrengthConfig, maxStrengthB;
        private ConfigEntry<bool> clearBeforePulseConfig;
        private ConfigEntry<bool> randomDeathPresetConfig;
        private ConfigEntry<int> selectedPlayer;
        internal int SelectedPlayer { get { return selectedPlayer.Value; } }

        internal bool Enabled
        {
            get { return ReadyToSend && channels.Mask != 0 && enabledConfig.Value && intensityScaleConfig.Value > 0f; }
        }

        private string BaseUrl
        {
            get { return "http://" + this.serviceHostConfig.Value + ":" + this.servicePortConfig.Value; }
        }

        private void Awake()
        {
            // The JIT must not resolve the concrete library until AssemblyResolve is installed.
            Assets.LoadLibraries();
            Initialize();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void Initialize()
        {
            waves = new WaveLibrary();
            try { waves.Refresh(); }
            catch (Exception e) { AddLog("Wave library unavailable: " + e.Message); }
            Instance = this;
            this.enabledConfig = Config.Bind("General", "Enabled", true, "Enable DG-LAB output.");
            this.toggleGuiKeyConfig = Config.Bind("General", "ToggleGuiKey", new KeyboardShortcut(KeyCode.F10), "Toggle DG-LAB GUI.");
            this.autoStartServerConfig = Config.Bind("Server", "AutoStartServer", false, "Start the selected connection when the game starts.");
            this.serverDirConfig = Config.Bind("Server", "ServerDirectory", Path.Combine(Paths.PluginPath, "stick.plugins.dglab.server"), "Directory that contains the relay service executable and config.toml.");
            modeConfig = Config.Bind("Connection", "Mode", "Official", "Official, Direct, Bundled or External");
            protocolConfig = Config.Bind("Connection", "Protocol", "v4", "v4 or v3");
            legacyV3Qr = Config.Bind("Connection", "LegacyV3Qr", false, "Use an unescaped WebSocket URL for older V3 scanners.");
            directHostConfig = Config.Bind("Connection", "DirectHost", "", "LAN IPv4 for the QR code, blank for automatic.");
            stopKey = Config.Bind("Safety", "StopKey", new KeyboardShortcut(KeyCode.F9), "Disable output, clear tasks and reset both channels.");
            this.serviceHostConfig = Config.Bind("Server", "ServiceHost", "127.0.0.1", "HTTP host for the relay service.");
            this.servicePortConfig = Config.Bind("Server", "ServicePort", 24800, "WebSocket port for local modes or HTTP port for External.");
            this.intensityScaleConfig = Config.Bind("Safety", "IntensityScale", 1.0f, "Multiplies generated pulse strength only.");
            this.maxStrengthConfig = Config.Bind("Safety", "MaxStrength", 1, "V3 manual A strength target. Pulse wave strength stays in the protocol's 0-100 range.");
            maxStrengthB = Config.Bind("Safety", "MaxStrengthB", maxStrengthConfig.Value, "V3 manual B strength target.");
            this.clearBeforePulseConfig = Config.Bind("Safety", "ClearBeforePulse", false, "Send clear to the target channel immediately before each pulse.");
            this.randomDeathPresetConfig = Config.Bind("Events", "RandomDeathPreset", true, "Choose two random built-in waves for death events, otherwise use the original wave.");
            selectedPlayer = Config.Bind("Events", "Player", 0, new ConfigDescription("0 = all local players, 1-4 = only this local player slot", new AcceptableValueRange<int>(0,4)));
            BindEvents();
            ConfigurePanel();

            this.harmony = new Harmony("stick.plugins.dglab");
            this.harmony.PatchAll(typeof(Plugin).Assembly);
            AddLog("F10 panel | F9 stop. Output requires manual arming after each connection.");
            if (autoStartServerConfig.Value) StartServer();
        }

        private void OnDestroy()
        {
            if (this.harmony != null)
            {
                this.harmony.UnpatchSelf();
            }
            StopServer();
            waves?.Dispose();
            DisposePanel();
            Instance = null;
        }

        private void OnApplicationQuit()
        {
            StopServer();
            waves?.Dispose();
        }

        private void Update()
        {
            if (this.toggleGuiKeyConfig.Value.IsDown())
            {
                this.showGui = !this.showGui;
            }
            DrainMainThreadQueue();
            if (stopKey.Value.IsDown() || (armed && !enabledConfig.Value)) EmergencyStop();
            if (link != null && Time.unscaledTime >= nextPoll) Poll();
            FlushSettings();
            if (Time.unscaledTime >= nextWaveCheck)
            {
                nextWaveCheck = Time.unscaledTime + 0.6f;
                waves.Poll(error => EnqueueMainThread(() => {
                    if (logs.Count == 0 || !logs[logs.Count-1].EndsWith(error)) AddLog(error);
                }));
            }
        }

        private void EnqueueMainThread(Action action)
        {
            lock (this.mainThreadQueueLock)
            {
                this.mainThreadQueue.Enqueue(action);
            }
        }

        private void DrainMainThreadQueue()
        {
            for (int i = 0; i < 8; i++)
            {
                Action action = null;
                lock (this.mainThreadQueueLock)
                {
                    if (this.mainThreadQueue.Count == 0)
                    {
                        return;
                    }
                    action = this.mainThreadQueue.Dequeue();
                }
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Logger.LogWarning("DG-LAB UI update warning: " + ex.Message);
                }
            }
        }

        private void AddLog(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            this.logs.Add(DateTime.Now.ToString("HH:mm:ss") + " " + text);
            while (this.logs.Count > 40)
            {
                this.logs.RemoveAt(0);
            }
            Logger.LogInfo(text);
        }

    }
}
