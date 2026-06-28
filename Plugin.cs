using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace StickPluginsDgLab
{
    [BepInPlugin("stick.plugins.dglab", "Stick Fight DG-LAB", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string ServerExeName = "simple-custom-dg-lab-server.exe";
        internal static Plugin Instance { get; private set; }

        private Harmony harmony;
        private Process serverProcess;
        private string startedServerExePath = "";
        private Rect windowRect = new Rect(18f, 18f, 520f, 720f);
        private Vector2 logScroll;
        private Texture2D qrTexture;
        private bool showGui = true;
        private string status = "Idle";
        private string qrCode = "";
        private string clientId = "";
        private string targetId = "";
        private bool bound;
        private bool pendingStrengthApply;
        private bool infoRequestInFlight;
        private float lastScaleValue;
        private float nextShootEmitTime;
        private int lastMaxStrengthValue;
        private int observedStrengthA = -1;
        private int observedStrengthB = -1;
        private int observedStrengthLimitA = -1;
        private int observedStrengthLimitB = -1;
        private readonly object mainThreadQueueLock = new object();
        private readonly Queue<Action> mainThreadQueue = new Queue<Action>();
        private readonly List<string> logs = new List<string>();
        private readonly List<HealthHandler> deathLatchedHandlers = new List<HealthHandler>();

        private ConfigEntry<bool> enabledConfig;
        private ConfigEntry<KeyboardShortcut> toggleGuiKeyConfig;
        private ConfigEntry<string> serverDirConfig;
        private ConfigEntry<string> serverExeConfig;
        private ConfigEntry<bool> autoStartServerConfig;
        private ConfigEntry<string> serviceHostConfig;
        private ConfigEntry<int> servicePortConfig;
        private ConfigEntry<float> intensityScaleConfig;
        private ConfigEntry<int> maxStrengthConfig;
        private ConfigEntry<bool> clearBeforePulseConfig;
        private ConfigEntry<bool> randomDeathPresetConfig;
        private ConfigEntry<float> damageCoeffConfig;
        private ConfigEntry<float> deathCoeffConfig;
        private ConfigEntry<float> attackCoeffConfig;
        private ConfigEntry<float> shootCoeffConfig;
        private ConfigEntry<float> jumpCoeffConfig;
        private ConfigEntry<float> blockedCoeffConfig;
        private ConfigEntry<float> punchBlockedCoeffConfig;
        private ConfigEntry<float> throwCoeffConfig;
        private ConfigEntry<float> pickupCoeffConfig;
        private ConfigEntry<float> killCoeffConfig;

        internal bool Enabled
        {
            get { return this.enabledConfig != null && this.enabledConfig.Value; }
        }

        private string BaseUrl
        {
            get { return "http://" + this.serviceHostConfig.Value + ":" + this.servicePortConfig.Value; }
        }

        private void Awake()
        {
            Instance = this;
            this.enabledConfig = Config.Bind("General", "Enabled", true, "Enable DG-LAB output.");
            this.toggleGuiKeyConfig = Config.Bind("General", "ToggleGuiKey", new KeyboardShortcut(KeyCode.F10), "Toggle DG-LAB GUI.");
            this.autoStartServerConfig = Config.Bind("Server", "AutoStartServer", false, "Start the bundled DG-LAB relay service when the game starts.");
            this.serverDirConfig = Config.Bind("Server", "ServerDirectory", Path.Combine(Paths.PluginPath, "stick.plugins.dglab.server"), "Directory that contains the relay service executable and config.toml.");
            this.serverExeConfig = Config.Bind("Server", "ServerExe", ServerExeName, "Relay service executable name.");
            this.serviceHostConfig = Config.Bind("Server", "ServiceHost", "127.0.0.1", "HTTP host for the relay service.");
            this.servicePortConfig = Config.Bind("Server", "ServicePort", 4503, "HTTP port for the relay service.");
            this.intensityScaleConfig = Config.Bind("Safety", "IntensityScale", 1.0f, "Multiplies generated pulse strength only.");
            this.maxStrengthConfig = Config.Bind("Safety", "MaxStrength", 50, "APP A/B channel strength target. Pulse wave strength stays in the protocol's 0-100 range.");
            this.clearBeforePulseConfig = Config.Bind("Safety", "ClearBeforePulse", false, "Send clear to the target channel immediately before each pulse.");
            this.randomDeathPresetConfig = Config.Bind("Events", "RandomDeathPreset", true, "Randomly choose one built-in preset or the original death wave for death events.");
            this.damageCoeffConfig = Config.Bind("Events", "DamageCoeff", 1.0f, "Damage pulse coefficient. 0 disables the event, 1 is full strength.");
            this.deathCoeffConfig = Config.Bind("Events", "DeathCoeff", 1.0f, "Death pulse coefficient. 0 disables the event, 1 is full strength.");
            this.attackCoeffConfig = Config.Bind("Events", "MeleeAttackCoeff", 0.09580839f, "Melee attack pulse coefficient. 0 disables the event, 1 is full strength.");
            this.shootCoeffConfig = Config.Bind("Events", "ShootCoeff", 0.1017964f, "Shoot pulse coefficient. 0 disables the event, 1 is full strength.");
            this.jumpCoeffConfig = Config.Bind("Events", "JumpCoeff", 0.1526946f, "Jump pulse coefficient. 0 disables the event, 1 is full strength.");
            this.blockedCoeffConfig = Config.Bind("Events", "BlockedCoeff", 0.1467066f, "Light blocked pulse coefficient. 0 disables the event, 1 is full strength.");
            this.punchBlockedCoeffConfig = Config.Bind("Events", "PunchBlockedCoeff", 1.0f, "Punch blocked pulse coefficient. 0 disables the event, 1 is full strength.");
            this.throwCoeffConfig = Config.Bind("Events", "ThrowCoeff", 0.1497006f, "Throw pulse coefficient. 0 disables the event, 1 is full strength.");
            this.pickupCoeffConfig = Config.Bind("Events", "PickupCoeff", 0.1017964f, "Pickup pulse coefficient. 0 disables the event, 1 is full strength.");
            this.killCoeffConfig = Config.Bind("Events", "KillCoeff", 0.1976048f, "Kill pulse coefficient. 0 disables the event, 1 is full strength.");

            this.harmony = new Harmony("stick.plugins.dglab");
            this.harmony.PatchAll(typeof(Plugin).Assembly);
            this.lastScaleValue = this.intensityScaleConfig.Value;
            this.lastMaxStrengthValue = this.maxStrengthConfig.Value;
            this.autoStartServerConfig.Value = false;
            AddLog("Loaded. Press F10 for DG-LAB GUI.");

            AddLog("Relay service auto-start is disabled; use Start Service in the GUI.");
        }

        private void OnDestroy()
        {
            if (this.harmony != null)
            {
                this.harmony.UnpatchSelf();
            }
            StopServer();
            Instance = null;
        }

        private void OnApplicationQuit()
        {
            StopServer();
        }

        private void Update()
        {
            if (this.toggleGuiKeyConfig.Value.IsDown())
            {
                this.showGui = !this.showGui;
            }
            DrainMainThreadQueue();
            UpdateDeathLatches();
        }

        private void OnGUI()
        {
            if (!this.showGui)
            {
                return;
            }
            this.windowRect = GUILayout.Window(884503, this.windowRect, DrawWindow, "Stick Fight DG-LAB");
        }

        private void DrawWindow(int id)
        {
            GUILayout.Label("Status: " + this.status);
            GUILayout.Label("APP bind hint: " + (this.bound ? "Seen" : "Unknown"));
            GUILayout.Label("Client ID: " + Short(this.clientId));
            GUILayout.Label("Target ID: " + Short(this.targetId));
            GUILayout.Label("APP strength A/B: " + FormatObservedStrength(this.observedStrengthA) + "/" + FormatObservedStrength(this.observedStrengthB)
                + " limit " + FormatObservedStrength(this.observedStrengthLimitA) + "/" + FormatObservedStrength(this.observedStrengthLimitB));

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start Service", GUILayout.Height(28f))) StartServer();
            if (GUILayout.Button("Stop Service", GUILayout.Height(28f))) StopServer();
            if (GUILayout.Button("Refresh QR", GUILayout.Height(28f))) RefreshInfoAsync();
            GUILayout.EndHorizontal();

            if (this.qrTexture != null)
            {
                GUILayout.Label(this.qrTexture, GUILayout.Width(220f), GUILayout.Height(220f));
            }
            if (!string.IsNullOrEmpty(this.qrCode))
            {
                GUILayout.TextArea(this.qrCode, GUILayout.Height(48f));
            }

            GUILayout.Label("Output");
            bool enabled = GUILayout.Toggle(this.enabledConfig.Value, "Enable output");
            if (enabled != this.enabledConfig.Value)
            {
                this.enabledConfig.Value = enabled;
                Config.Save();
            }
            bool clearBeforePulse = GUILayout.Toggle(this.clearBeforePulseConfig.Value, "Clear before each pulse");
            if (clearBeforePulse != this.clearBeforePulseConfig.Value)
            {
                this.clearBeforePulseConfig.Value = clearBeforePulse;
                Config.Save();
            }
            DrawCoeff("Damage", this.damageCoeffConfig);
            DrawCoeff("Death", this.deathCoeffConfig);
            bool randomDeathPreset = GUILayout.Toggle(this.randomDeathPresetConfig.Value, "Random death preset");
            if (randomDeathPreset != this.randomDeathPresetConfig.Value)
            {
                this.randomDeathPresetConfig.Value = randomDeathPreset;
                Config.Save();
            }
            DrawCoeff("Melee attack", this.attackCoeffConfig);
            DrawCoeff("Shoot", this.shootCoeffConfig);
            DrawCoeff("Jump", this.jumpCoeffConfig);
            DrawCoeff("Light blocked", this.blockedCoeffConfig);
            DrawCoeff("Punch blocked", this.punchBlockedCoeffConfig);
            DrawCoeff("Throw", this.throwCoeffConfig);
            DrawCoeff("Pickup", this.pickupCoeffConfig);
            DrawCoeff("Kill", this.killCoeffConfig);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Scale " + this.intensityScaleConfig.Value.ToString("0.00"), GUILayout.Width(110f));
            float newScale = GUILayout.HorizontalSlider(this.intensityScaleConfig.Value, 0f, 1f);
            if (Mathf.Abs(newScale - this.intensityScaleConfig.Value) > 0.005f)
            {
                this.intensityScaleConfig.Value = newScale;
                this.lastScaleValue = newScale;
                Config.Save();
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("APP Max " + this.maxStrengthConfig.Value, GUILayout.Width(110f));
            int newMax = Mathf.RoundToInt(GUILayout.HorizontalSlider(this.maxStrengthConfig.Value, 1, 200));
            if (newMax != this.maxStrengthConfig.Value)
            {
                this.maxStrengthConfig.Value = newMax;
                Config.Save();
                ApplyStrengthSettings(false);
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("APP A/B strength target: " + GetAppStrengthTarget());
            if (GUILayout.Button("Apply APP Strength", GUILayout.Height(26f)))
            {
                ApplyStrengthSettings(true);
            }

            GUILayout.Label("Test output");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Jump")) EmitJump();
            if (GUILayout.Button("Punch Blocked")) EmitBlocked(true);
            if (GUILayout.Button("Light Blocked")) EmitBlocked(false);
            if (GUILayout.Button("Punch")) EmitAttack(false, 0.5f);
            if (GUILayout.Button("Shoot")) EmitAttack(true, 0.8f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Damage 10")) EmitDamage(10f, DamageType.Other);
            if (GUILayout.Button("Damage 35")) EmitDamage(35f, DamageType.Other);
            if (GUILayout.Button("Death")) EmitDeath();
            if (GUILayout.Button("Clear")) ClearOutput();
            GUILayout.EndHorizontal();

            this.logScroll = GUILayout.BeginScrollView(this.logScroll, GUILayout.Height(120f));
            for (int i = Math.Max(0, this.logs.Count - 12); i < this.logs.Count; i++)
            {
                GUILayout.Label(this.logs[i]);
            }
            GUILayout.EndScrollView();

            GUI.DragWindow(new Rect(0, 0, 10000, 24));
        }

        internal static bool IsLocalController(Controller controller)
        {
            return controller != null && controller.HasControl && !controller.isAI;
        }

        private static void DrawCoeff(string label, ConfigEntry<float> entry)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label + " " + entry.Value.ToString("0.00"), GUILayout.Width(150f));
            float value = GUILayout.HorizontalSlider(entry.Value, 0f, 1f);
            if (Mathf.Abs(value - entry.Value) > 0.005f)
            {
                entry.Value = value;
                if (Instance != null)
                {
                    Instance.Config.Save();
                }
            }
            GUILayout.EndHorizontal();
        }

        internal static bool IsAttackBlocked(Controller attacker, BlockHandler targetBlock, Vector3 attackDirection, bool requireFreshBlock)
        {
            if (!IsLocalController(attacker) || targetBlock == null || !targetBlock.isBlocking)
            {
                return false;
            }
            if (requireFreshBlock && targetBlock.sinceBlockStart >= 0.3f)
            {
                return false;
            }
            return Vector3.Angle(-targetBlock.blockAngle, attackDirection) < targetBlock.blockForce * 40f;
        }

        internal void EmitDamage(float damage, DamageType type)
        {
            if (!this.Enabled || this.damageCoeffConfig.Value <= 0.001f)
            {
                return;
            }
            int strength = ScaleStrength(Mathf.Lerp(55f, 100f, Mathf.Clamp01(damage / 55f)) * this.damageCoeffConfig.Value);
            string pulse;
            if (damage >= 45f || type == DamageType.LocalDamage)
            {
                pulse = WaveBurst(strength, 112, 2, 0);
            }
            else if (damage >= 20f)
            {
                pulse = WaveBurst(strength, 92, 2, 0);
            }
            else
            {
                pulse = WaveBurst(strength, 68, 1, 0);
            }
            SendPulseBoth(pulse, "damage " + damage.ToString("0.0"));
        }

        internal void EmitDeath()
        {
            if (!this.Enabled || this.deathCoeffConfig.Value <= 0.001f)
            {
                return;
            }
            int strength = ScaleStrength(100f * this.deathCoeffConfig.Value);
            if (this.randomDeathPresetConfig.Value)
            {
                int firstPresetIndex = UnityEngine.Random.Range(0, DeathPresetWaves.Length);
                int secondPresetIndex = UnityEngine.Random.Range(0, DeathPresetWaves.Length);
                SendPriorityPresetPairBoth(DeathPresetWaves[firstPresetIndex], DeathPresetWaves[secondPresetIndex], "death preset");
                return;
            }
            SendPriorityPulseBoth(WaveDeath(strength), "death");
        }

        internal bool TryLatchDeath(HealthHandler handler)
        {
            if (handler == null)
            {
                return false;
            }
            for (int i = 0; i < this.deathLatchedHandlers.Count; i++)
            {
                if (this.deathLatchedHandlers[i] == handler)
                {
                    return false;
                }
            }
            this.deathLatchedHandlers.Add(handler);
            return true;
        }

        private void UpdateDeathLatches()
        {
            for (int i = this.deathLatchedHandlers.Count - 1; i >= 0; i--)
            {
                HealthHandler handler = this.deathLatchedHandlers[i];
                if (handler == null)
                {
                    this.deathLatchedHandlers.RemoveAt(i);
                    continue;
                }
                CharacterInformation info = handler.GetComponent<CharacterInformation>();
                if (info == null || !info.isDead)
                {
                    this.deathLatchedHandlers.RemoveAt(i);
                }
            }
        }

        internal void EmitAttack(bool gun, float weight)
        {
            float coeff = gun ? this.shootCoeffConfig.Value : this.attackCoeffConfig.Value;
            if (!this.Enabled || coeff <= 0.001f)
            {
                return;
            }
            if (gun)
            {
                float now = Time.unscaledTime;
                if (now < this.nextShootEmitTime)
                {
                    return;
                }
                this.nextShootEmitTime = now + WaveDurationSeconds(WaveShotFrameCount());
            }
            int strength = gun ? ScaleStrength((80f + 20f * weight) * coeff) : ScaleStrength((85f + 15f * weight) * coeff);
            SendPulseBoth(gun ? WaveShot(strength) : WaveSwing(strength), gun ? "shoot" : "melee");
        }

        internal void EmitJump()
        {
            if (!this.Enabled || this.jumpCoeffConfig.Value <= 0.001f)
            {
                return;
            }
            SendPulseBoth(WaveRise(ScaleStrength(90f * this.jumpCoeffConfig.Value)), "jump");
        }

        internal void EmitBlocked(bool heavy)
        {
            float coeff = heavy ? this.punchBlockedCoeffConfig.Value : this.blockedCoeffConfig.Value;
            if (!this.Enabled || coeff <= 0.001f)
            {
                return;
            }
            if (heavy)
            {
                SendPriorityPulseBoth(WaveBlockedHeavy(ScaleStrength(100f * coeff)), "punch blocked");
            }
            else
            {
                SendPulseBoth(WaveBlockedLight(ScaleStrength(85f * coeff)), "blocked light");
            }
        }

        internal void EmitThrow()
        {
            if (!this.Enabled || this.throwCoeffConfig.Value <= 0.001f)
            {
                return;
            }
            SendPulseBoth(WaveSweep(ScaleStrength(90f * this.throwCoeffConfig.Value)), "throw");
        }

        internal void EmitPickup()
        {
            if (!this.Enabled || this.pickupCoeffConfig.Value <= 0.001f)
            {
                return;
            }
            SendPulseBoth(WaveDoubleTap(ScaleStrength(80f * this.pickupCoeffConfig.Value)), "pickup");
        }

        internal void EmitKill()
        {
            if (!this.Enabled || this.killCoeffConfig.Value <= 0.001f)
            {
                return;
            }
            SendPulseBoth(WaveReward(ScaleStrength(95f * this.killCoeffConfig.Value)), "kill");
        }

        private int ScaleStrength(float value)
        {
            return Mathf.Clamp(Mathf.RoundToInt(value * this.intensityScaleConfig.Value), 1, 100);
        }

        private void ApplyStrengthSettings(bool force)
        {
            this.lastScaleValue = this.intensityScaleConfig.Value;
            this.lastMaxStrengthValue = this.maxStrengthConfig.Value;

            int appStrength = GetAppStrengthTarget();
            if (!this.bound || string.IsNullOrEmpty(this.targetId))
            {
                this.pendingStrengthApply = true;
                this.status = "Waiting for APP bind before strength apply";
                RefreshInfoAsync();
                return;
            }
            this.pendingStrengthApply = false;
            ApplyStrengthSequenceAsync(appStrength);
        }

        private void ApplyStrengthSequenceAsync(int appStrength)
        {
            this.status = "Applying APP strength " + appStrength;
            string baseUrl = this.BaseUrl;
            ThreadPool.QueueUserWorkItem(delegate
            {
                RefreshStrengthInfoAsync();
                Thread.Sleep(120);
                PostJsonSync(baseUrl + "/dungeon_lab_strength_message", "{\"channel\":1,\"mode\":2,\"value\":" + appStrength + "}", "set strength A");
                Thread.Sleep(220);
                PostJsonSync(baseUrl + "/dungeon_lab_strength_message", "{\"channel\":2,\"mode\":2,\"value\":" + appStrength + "}", "set strength B");
                Thread.Sleep(420);
                PostJsonSync(baseUrl + "/dungeon_lab_strength_message", "{\"channel\":1,\"mode\":2,\"value\":" + appStrength + "}", "confirm strength A");
                Thread.Sleep(220);
                PostJsonSync(baseUrl + "/dungeon_lab_strength_message", "{\"channel\":2,\"mode\":2,\"value\":" + appStrength + "}", "confirm strength B");
                Thread.Sleep(250);
                RefreshStrengthInfoAsync();
            });
        }

        private int GetAppStrengthTarget()
        {
            return Mathf.Clamp(this.maxStrengthConfig.Value, 1, 200);
        }

        private void SendStrength(int channel, int mode, int value, string label)
        {
            string json = "{\"channel\":" + channel + ",\"mode\":" + mode + ",\"value\":" + value + "}";
            PostJsonAsync("/dungeon_lab_strength_message", json, label);
        }

        private void SendPulse(int channel, string pulse, string label)
        {
            if (this.clearBeforePulseConfig.Value)
            {
                SendClear(channel, "pre-clear " + label);
            }
            if (NeedsChannelStrength(channel))
            {
                string escapedPulse = pulse.Replace("\\", "\\\\").Replace("\"", "\\\"");
                string baseUrl = this.BaseUrl;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    SendStrengthIfNeededSync(baseUrl, channel, "pre-strength " + label);
                    PostJsonSync(baseUrl + "/dungeon_lab_pulse_message", "{\"channel\":" + channel + ",\"pulse\":\"" + escapedPulse + "\"}", label);
                });
                return;
            }
            string json = "{\"channel\":" + channel + ",\"pulse\":\"" + pulse.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
            PostJsonAsync("/dungeon_lab_pulse_message", json, label);
        }

        private bool NeedsChannelStrength(int channel)
        {
            int target = GetAppStrengthTarget();
            int observed = channel == 1 ? this.observedStrengthA : this.observedStrengthB;
            return observed >= 0 && observed != target;
        }

        private void SendPulseBoth(string pulse, string label)
        {
            SendPulse(1, pulse, label + " A");
            SendPulse(2, pulse, label + " B");
        }

        private void SendPriorityPulseBoth(string pulse, string label)
        {
            string escapedPulse = pulse.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string baseUrl = this.BaseUrl;
            ThreadPool.QueueUserWorkItem(delegate
            {
                SendStrengthIfNeededSync(baseUrl, 1, "priority pre-strength A " + label);
                SendStrengthIfNeededSync(baseUrl, 2, "priority pre-strength B " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_clear_message", "{\"channel\":1}", "priority clear A " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_clear_message", "{\"channel\":2}", "priority clear B " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_pulse_message", "{\"channel\":1,\"pulse\":\"" + escapedPulse + "\"}", label + " A");
                PostJsonSync(baseUrl + "/dungeon_lab_pulse_message", "{\"channel\":2,\"pulse\":\"" + escapedPulse + "\"}", label + " B");
            });
        }

        private void SendPriorityPresetBoth(string preset, string label)
        {
            string escapedPreset = preset.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string baseUrl = this.BaseUrl;
            ThreadPool.QueueUserWorkItem(delegate
            {
                SendStrengthIfNeededSync(baseUrl, 1, "priority pre-strength A " + label);
                SendStrengthIfNeededSync(baseUrl, 2, "priority pre-strength B " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_clear_message", "{\"channel\":1}", "priority clear A " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_clear_message", "{\"channel\":2}", "priority clear B " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_preset_pulse_message", "{\"channel\":1,\"preset\":\"" + escapedPreset + "\"}", label + " A");
                PostJsonSync(baseUrl + "/dungeon_lab_preset_pulse_message", "{\"channel\":2,\"preset\":\"" + escapedPreset + "\"}", label + " B");
            });
        }

        private void SendPriorityPresetPairBoth(string firstPreset, string secondPreset, string label)
        {
            string first = firstPreset.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string second = secondPreset.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string baseUrl = this.BaseUrl;
            ThreadPool.QueueUserWorkItem(delegate
            {
                SendStrengthIfNeededSync(baseUrl, 1, "priority pre-strength A " + label);
                SendStrengthIfNeededSync(baseUrl, 2, "priority pre-strength B " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_clear_message", "{\"channel\":1}", "priority clear A " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_clear_message", "{\"channel\":2}", "priority clear B " + label);
                PostJsonSync(baseUrl + "/dungeon_lab_preset_pulse_message", "{\"channel\":1,\"preset\":\"" + first + "\"}", label + " 1 A");
                PostJsonSync(baseUrl + "/dungeon_lab_preset_pulse_message", "{\"channel\":2,\"preset\":\"" + first + "\"}", label + " 1 B");
                PostJsonSync(baseUrl + "/dungeon_lab_preset_pulse_message", "{\"channel\":1,\"preset\":\"" + second + "\"}", label + " 2 A");
                PostJsonSync(baseUrl + "/dungeon_lab_preset_pulse_message", "{\"channel\":2,\"preset\":\"" + second + "\"}", label + " 2 B");
            });
        }

        private void SendStrengthIfNeededSync(string baseUrl, int channel, string label)
        {
            int target = GetAppStrengthTarget();
            int observed = channel == 1 ? this.observedStrengthA : this.observedStrengthB;
            if (observed < 0 || observed == target)
            {
                return;
            }
            PostJsonSync(baseUrl + "/dungeon_lab_strength_message", "{\"channel\":" + channel + ",\"mode\":2,\"value\":" + target + "}", label);
            EnqueueMainThread(delegate
            {
                if (channel == 1)
                {
                    this.observedStrengthA = target;
                }
                else
                {
                    this.observedStrengthB = target;
                }
            });
        }

        private void ClearOutput()
        {
            SendClear(1, "clear A");
            SendClear(2, "clear B");
        }

        private void SendClear(int channel, string label)
        {
            PostJsonAsync("/dungeon_lab_clear_message", "{\"channel\":" + channel + "}", label);
        }

        private void PostJsonAsync(string path, string json, string label)
        {
            try
            {
                WebClient client = new TimeoutWebClient(650);
                client.Headers[HttpRequestHeader.ContentType] = "application/json";
                client.UploadDataCompleted += delegate(object sender, UploadDataCompletedEventArgs args)
                {
                    client.Dispose();
                    if (args.Error != null)
                    {
                        string message = args.Error.Message;
                        EnqueueMainThread(delegate { this.status = "Send failed: " + message; });
                        return;
                    }
                    EnqueueMainThread(delegate { this.status = "Sent " + label; });
                };
                client.UploadDataAsync(new Uri(this.BaseUrl + path), "POST", Encoding.UTF8.GetBytes(json));
            }
            catch (Exception ex)
            {
                string message = ex.Message;
                EnqueueMainThread(delegate { this.status = "Send failed: " + message; });
            }
        }

        private void PostJsonSync(string url, string json, string label)
        {
            try
            {
                using (WebClient client = new TimeoutWebClient(650))
                {
                    client.Headers[HttpRequestHeader.ContentType] = "application/json";
                    client.UploadData(new Uri(url), "POST", Encoding.UTF8.GetBytes(json));
                }
                EnqueueMainThread(delegate { this.status = "Sent " + label; });
            }
            catch (Exception ex)
            {
                string message = ex.Message;
                EnqueueMainThread(delegate { this.status = "Send failed: " + message; });
            }
        }

        private void RefreshInfoAsync()
        {
            if (this.infoRequestInFlight)
            {
                return;
            }
            this.infoRequestInFlight = true;
            try
            {
                WebClient client = new TimeoutWebClient(650);
                client.DownloadDataCompleted += delegate(object sender, DownloadDataCompletedEventArgs args)
                {
                    client.Dispose();
                    if (args.Error != null)
                    {
                        string message = args.Error.Message;
                        EnqueueMainThread(delegate
                        {
                            this.status = "Service offline: " + message;
                            this.infoRequestInFlight = false;
                        });
                        return;
                    }

                    string info = Encoding.UTF8.GetString(args.Result);
                    string newClientId = ExtractJsonString(info, "clientId");
                    string newTargetId = ExtractJsonString(info, "targetId");
                    string newQrCode = ExtractJsonString(info, "qrCode");
                    bool newBound = info.IndexOf("\"bound\":true", StringComparison.OrdinalIgnoreCase) >= 0;
                    EnqueueMainThread(delegate
                    {
                        bool wasBound = this.bound;
                        this.clientId = newClientId;
                        this.targetId = newTargetId;
                        this.qrCode = newQrCode;
                        this.bound = newBound;
                        this.status = this.bound ? "APP bound" : (!string.IsNullOrEmpty(this.clientId) ? "Waiting for scan" : "Service ready, no temp client");
                        this.infoRequestInFlight = false;
                        if (this.bound && this.pendingStrengthApply)
                        {
                            ApplyStrengthSettings(true);
                        }
                    });
                    if (!string.IsNullOrEmpty(newClientId))
                    {
                        RefreshQrAsync();
                    }
                };
                client.DownloadDataAsync(new Uri(this.BaseUrl + "/dungeon_lab_temp_client_info"));
            }
            catch (Exception ex)
            {
                string message = ex.Message;
                EnqueueMainThread(delegate
                {
                    this.status = "Service offline: " + message;
                    this.infoRequestInFlight = false;
                });
            }
        }

        private void RefreshQrAsync()
        {
            try
            {
                WebClient client = new TimeoutWebClient(650);
                client.DownloadDataCompleted += delegate(object sender, DownloadDataCompletedEventArgs args)
                {
                    client.Dispose();
                    if (args.Error != null || args.Result == null || args.Result.Length <= 8)
                    {
                        return;
                    }
                    byte[] png = args.Result;
                    EnqueueMainThread(delegate
                    {
                        Texture2D tex = new Texture2D(2, 2);
                        if (tex.LoadImage(png))
                        {
                            if (this.qrTexture != null)
                            {
                                Destroy(this.qrTexture);
                            }
                            this.qrTexture = tex;
                        }
                    });
                };
                client.DownloadDataAsync(new Uri(this.BaseUrl + "/dungeon_lab_temp_client_qr.png"));
            }
            catch
            {
            }
        }

        private void RefreshStrengthInfoAsync()
        {
            try
            {
                WebClient client = new TimeoutWebClient(650);
                client.DownloadDataCompleted += delegate(object sender, DownloadDataCompletedEventArgs args)
                {
                    client.Dispose();
                    if (args.Error != null || args.Result == null)
                    {
                        return;
                    }
                    string info = Encoding.UTF8.GetString(args.Result);
                    string strengthA = ExtractJsonNumber(info, "strengthA");
                    string strengthB = ExtractJsonNumber(info, "strengthB");
                    string limitA = ExtractJsonNumber(info, "strengthLimitA");
                    string limitB = ExtractJsonNumber(info, "strengthLimitB");
                    EnqueueMainThread(delegate
                    {
                        if (!string.IsNullOrEmpty(strengthA) && !string.IsNullOrEmpty(strengthB))
                        {
                            int parsedA;
                            int parsedB;
                            int parsedLimitA;
                            int parsedLimitB;
                            if (int.TryParse(strengthA, out parsedA))
                            {
                                this.observedStrengthA = parsedA;
                            }
                            if (int.TryParse(strengthB, out parsedB))
                            {
                                this.observedStrengthB = parsedB;
                            }
                            if (int.TryParse(limitA, out parsedLimitA))
                            {
                                this.observedStrengthLimitA = parsedLimitA;
                            }
                            if (int.TryParse(limitB, out parsedLimitB))
                            {
                                this.observedStrengthLimitB = parsedLimitB;
                            }
                            int target = GetAppStrengthTarget();
                            if ((this.observedStrengthLimitA >= 0 && this.observedStrengthLimitA < target)
                                || (this.observedStrengthLimitB >= 0 && this.observedStrengthLimitB < target))
                            {
                                this.status = "APP strength limit below target: " + FormatObservedStrength(this.observedStrengthLimitA) + "/" + FormatObservedStrength(this.observedStrengthLimitB);
                            }
                            else
                            {
                                this.status = "APP strength A/B " + strengthA + "/" + strengthB + " limit " + FormatObservedStrength(this.observedStrengthLimitA) + "/" + FormatObservedStrength(this.observedStrengthLimitB);
                            }
                        }
                    });
                };
                client.DownloadDataAsync(new Uri(this.BaseUrl + "/dungeon_lab_temp_strength_info"));
            }
            catch
            {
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

        private sealed class TimeoutWebClient : WebClient
        {
            private readonly int timeoutMs;

            internal TimeoutWebClient(int timeoutMs)
            {
                this.timeoutMs = timeoutMs;
            }

            protected override WebRequest GetWebRequest(Uri address)
            {
                WebRequest request = base.GetWebRequest(address);
                request.Timeout = this.timeoutMs;
                HttpWebRequest httpRequest = request as HttpWebRequest;
                if (httpRequest != null)
                {
                    httpRequest.ReadWriteTimeout = this.timeoutMs;
                }
                return request;
            }
        }

        private void StartServer()
        {
            try
            {
                if (this.serverProcess != null && !this.serverProcess.HasExited)
                {
                    this.status = "Service already running";
                    return;
                }
                string dir = this.serverDirConfig.Value;
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    dir = Path.Combine(Paths.PluginPath, "stick.plugins.dglab.server");
                    this.serverDirConfig.Value = dir;
                }
                string exe = Path.Combine(dir, this.serverExeConfig.Value);
                if (!File.Exists(exe))
                {
                    this.status = "Missing service exe: " + exe;
                    AddLog(this.status);
                    return;
                }
                this.startedServerExePath = Path.GetFullPath(exe);
                this.serverProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = this.serverExeConfig.Value,
                    WorkingDirectory = dir,
                    UseShellExecute = true
                });
                this.status = "Service process started. Click Refresh QR after it is ready.";
                AddLog("Started relay service process.");
            }
            catch (Exception ex)
            {
                this.status = "Start failed: " + ex.Message;
                AddLog(this.status);
            }
        }

        private void StopServer()
        {
            try
            {
                if (this.serverProcess != null && !this.serverProcess.HasExited)
                {
                    this.serverProcess.Kill();
                    this.serverProcess.WaitForExit(1000);
                    AddLog("Stopped relay service.");
                }
                KillBundledServerProcesses();
            }
            catch (Exception ex)
            {
                AddLog("Stop warning: " + ex.Message);
            }
            finally
            {
                this.serverProcess = null;
            }
        }

        private void KillBundledServerProcesses()
        {
            string exePath = this.startedServerExePath;
            if (string.IsNullOrEmpty(exePath))
            {
                string dir = this.serverDirConfig != null ? this.serverDirConfig.Value : "";
                if (string.IsNullOrEmpty(dir))
                {
                    dir = Path.Combine(Paths.PluginPath, "stick.plugins.dglab.server");
                }
                exePath = Path.GetFullPath(Path.Combine(dir, this.serverExeConfig != null ? this.serverExeConfig.Value : ServerExeName));
            }

            Process[] processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ServerExeName));
            for (int i = 0; i < processes.Length; i++)
            {
                Process process = processes[i];
                try
                {
                    if (!process.HasExited && SamePath(process.MainModule.FileName, exePath))
                    {
                        process.Kill();
                        process.WaitForExit(1000);
                    }
                }
                catch
                {
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        private static bool SamePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
            {
                return false;
            }
            return string.Equals(Path.GetFullPath(left).TrimEnd('\\'), Path.GetFullPath(right).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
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

        private static string ExtractJsonString(string json, string key)
        {
            string marker = "\"" + key + "\":\"";
            int start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return "";
            }
            start += marker.Length;
            StringBuilder builder = new StringBuilder();
            bool escape = false;
            for (int i = start; i < json.Length; i++)
            {
                char c = json[i];
                if (escape)
                {
                    builder.Append(c);
                    escape = false;
                }
                else if (c == '\\')
                {
                    escape = true;
                }
                else if (c == '"')
                {
                    break;
                }
                else
                {
                    builder.Append(c);
                }
            }
            return builder.ToString();
        }

        private static string ExtractJsonNumber(string json, string key)
        {
            string marker = "\"" + key + "\":";
            int start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return "";
            }
            start += marker.Length;
            int end = start;
            while (end < json.Length && json[end] >= '0' && json[end] <= '9')
            {
                end++;
            }
            return end > start ? json.Substring(start, end - start) : "";
        }

        private static string Short(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= 12)
            {
                return value;
            }
            return value.Substring(0, 8) + "...";
        }

        private static string FormatObservedStrength(int value)
        {
            return value >= 0 ? value.ToString() : "?";
        }

        private static readonly string[] DeathPresetWaves =
        {
            @"Dungeonlab+pulse:35,1,8=0,20,0,1,1/0.00-1,20.00-0,40.00-0,60.00-0,80.00-0,100.00-1,100.00-1,100.00-1",
            @"Dungeonlab+pulse:5,1,8=0,32,19,2,1/0.00-1,16.65-0,33.30-0,50.00-0,66.65-0,83.30-0,100.00-1,92.00-0,84.00-0,76.00-0,68.00-1",
            @"Dungeonlab+pulse:0,1,8=0,34,19,1,1/100.00-1,0.00-1,100.00-1,66.65-0,33.30-0,0.00-1,0.00-0,0.00-1",
            @"Dungeonlab+pulse:5,1,8=0,20,19,1,1/0.00-1,28.55-1,0.00-1,52.50-1,0.00-1,73.40-1,0.00-1,87.25-1,0.00-1,100.00-1,0.00-1",
            @"Dungeonlab+pulse:5,1,8=0,20,19,1,1/0.00-1,28.55-1,0.00-1,52.50-1,0.00-1,73.40-1,0.00-1,87.25-1,0.00-1,100.00-1,0.00-1",
            @"Dungeonlab+pulse:5,1,16=65,20,5,1,1/100.00-1,100.00-1+section+0,20,19,1,1/0.00-1,0.00-0,0.00-0,0.00-0,0.00-1,75.00-1,83.30-0,91.65-0,100.00-1,0.00-1,0.00-0,0.00-0,0.00-0,0.00-1",
            @"Dungeonlab+pulse:0,1,16=52,16,0,2,1/100.00-1,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-1+section+0,20,0,1,1/100.00-1,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-0,100.00-1",
            @"Dungeonlab+pulse:5,1,8=0,20,19,1,1/0.00-1,20.00-0,40.00-0,60.00-0,80.00-0,100.00-1,0.00-1,25.00-0,50.00-0,75.00-0,100.00-1,0.00-1,33.30-0,66.65-0,100.00-1,0.00-1,50.00-0,100.00-1,0.00-1,100.00-1,0.00-1,100.00-1,0.00-1,100.00-1,0.00-1,100.00-1",
            @"Dungeonlab+pulse:0,1,8=0,38,24,2,1/100.00-1,100.00-0,100.00-1,0.00-1",
            @"Dungeonlab+pulse:20,1,16=0,30,44,2,1/0.00-1,33.30-0,66.65-0,100.00-1",
            @"Dungeonlab+pulse:5,1,16=0,60,51,4,1/0.00-1,50.00-0,100.00-1,73.35-1",
            @"Dungeonlab+pulse:25,1,8=4,0,38,1,1/33.50-1,66.75-0,100.00-1+section+44,54,34,1,1/100.00-1,100.00-1",
            @"Dungeonlab+pulse:15,1,8=14,20,40,1,1/100.00-1,100.00-0,100.00-1,0.00-1,0.00-0,0.00-0,0.00-1+section+65,20,39,1,1/100.00-1,100.00-0,100.00-0,100.00-1",
            @"Dungeonlab+pulse:0,1,8=78,64,19,1,1/100.00-1,100.00-0,100.00-0,100.00-1+section+0,20,19,3,1/0.00-1,33.30-0,66.65-0,100.00-1",
            @"Dungeonlab+pulse:5,1,8=0,20,35,3,1/0.00-1,25.00-0,50.00-0,75.00-0,100.00-1,100.00-1,100.00-1,0.00-1,0.00-0,0.00-1+section+0,20,21,1,1/0.00-1,100.00-1",
            @"Dungeonlab+pulse:18,1,8=27,7,32,3,1/0.00-1,11.10-0,22.20-0,33.30-0,44.40-0,55.50-0,66.60-0,77.70-0,88.80-0,100.00-1+section+0,20,39,2,1/0.00-1,100.00-1",
        };

        private static string WaveBurst(int s, int f, int hits, int gap)
        {
            List<string> frames = new List<string>();
            for (int i = 0; i < hits; i++)
            {
                int hit = Mathf.Clamp(s - i * 3, 1, 100);
                frames.Add(SolidFrame(f + i * 4, hit));
            }
            return "[" + string.Join(",", frames.ToArray()) + "]";
        }

        private static string WaveShot(int s)
        {
            return "[" + string.Join(",", new[]
            {
                SolidFrame(15, s)
            }) + "]";
        }

        private static int WaveShotFrameCount()
        {
            return 1;
        }

        private static float WaveDurationSeconds(int frameCount)
        {
            return Mathf.Max(1, frameCount) * 0.1f;
        }

        private static string WaveSwing(int s)
        {
            return "[" + string.Join(",", new[]
            {
                FlatFrame(18, Mathf.Max(1, s - 10), s, s, Mathf.Max(1, s - 6))
            }) + "]";
        }

        private static string WaveRise(int s)
        {
            return "[" + string.Join(",", new[]
            {
                FlatFrame(12, Mathf.Max(1, s - 18), Mathf.Max(1, s - 8), s, Mathf.Max(1, s - 12))
            }) + "]";
        }

        private static string WaveBlockedHeavy(int s)
        {
            List<string> frames = new List<string>();
            for (int i = 0; i < 10; i++)
            {
                int hit = i == 0 ? 100 : Mathf.Clamp(s - i * 4, 55, 100);
                int f = i % 2 == 0 ? 10 : 15;
                frames.Add(SolidFrame(f, hit));
            }
            return "[" + string.Join(",", frames.ToArray()) + "]";
        }

        private static string WaveBlockedLight(int s)
        {
            return "[" + string.Join(",", new[]
            {
                FlatFrame(12, s, Mathf.Max(1, s - 8), Mathf.Max(1, s - 12), Mathf.Max(1, s - 16))
            }) + "]";
        }

        private static string WaveSweep(int s)
        {
            return "[" + string.Join(",", new[]
            {
                FlatFrame(15, Mathf.Max(1, s - 22), Mathf.Max(1, s - 8), s, Mathf.Max(1, s - 14))
            }) + "]";
        }

        private static string WaveDoubleTap(int s)
        {
            return "[" + string.Join(",", new[]
            {
                SolidFrame(10, s)
            }) + "]";
        }

        private static string WaveReward(int s)
        {
            return "[" + string.Join(",", new[]
            {
                FlatFrame(20, Mathf.Max(1, s - 20), s, Mathf.Max(1, s - 8), Mathf.Max(1, s - 14))
            }) + "]";
        }

        private static string WaveDeath(int s)
        {
            List<string> frames = new List<string>();
            for (int i = 0; i < 30; i++)
            {
                int hit = i == 0 ? 100 : Mathf.Clamp(s - i * 2, 45, 100);
                int f = i % 3 == 0 ? 10 : (i % 3 == 1 ? 15 : 20);
                frames.Add(SolidFrame(f, hit));
            }
            return "[" + string.Join(",", frames.ToArray()) + "]";
        }

        private static string SolidFrame(int frequency, int strength)
        {
            return FlatFrame(frequency, strength, strength, strength, strength);
        }

        private static string Frame(int f1, int s1, int f2, int s2, int f3, int s3, int f4, int s4)
        {
            return "\"" + Hex(f1) + Hex(f2) + Hex(f3) + Hex(f4) + Hex(s1) + Hex(s2) + Hex(s3) + Hex(s4) + "\"";
        }

        private static string FlatFrame(int frequency, int s1, int s2, int s3, int s4)
        {
            return Frame(frequency, s1, frequency, s2, frequency, s3, frequency, s4);
        }

        private static string Hex(int value)
        {
            value = Mathf.Clamp(value, 0, 255);
            return value.ToString("X2");
        }

    }

    [HarmonyPatch(typeof(HealthHandler), "TakeDamage", new Type[] { typeof(float), typeof(Controller), typeof(DamageType), typeof(bool), typeof(Vector3), typeof(Vector3) })]
    internal static class HealthHandlerTakeDamagePatch
    {
        private static void Postfix(HealthHandler __instance, float damage, DamageType dmgType, bool __result)
        {
            if (!__result || Plugin.Instance == null || __instance == null)
            {
                return;
            }
            Controller controller = __instance.GetComponent<Controller>();
            if (Plugin.IsLocalController(controller))
            {
                Plugin.Instance.EmitDamage(damage, dmgType);
            }
        }
    }

    [HarmonyPatch(typeof(HealthHandler), "TakeDamage", new Type[] { typeof(float), typeof(byte), typeof(bool) })]
    internal static class HealthHandlerNetworkTakeDamagePatch
    {
        private static void Postfix(HealthHandler __instance, float damage)
        {
            if (Plugin.Instance == null || __instance == null)
            {
                return;
            }
            Controller controller = __instance.GetComponent<Controller>();
            if (Plugin.IsLocalController(controller))
            {
                Plugin.Instance.EmitDamage(damage, DamageType.Other);
            }
        }
    }

    [HarmonyPatch(typeof(HealthHandler), "Die")]
    internal static class HealthHandlerDiePatch
    {
        private static void Prefix(HealthHandler __instance)
        {
            if (Plugin.Instance == null || __instance == null)
            {
                return;
            }
            CharacterInformation info = __instance.GetComponent<CharacterInformation>();
            Controller controller = __instance.GetComponent<Controller>();
            if (Plugin.IsLocalController(controller) && Plugin.Instance.TryLatchDeath(__instance))
            {
                Plugin.Instance.EmitDeath();
            }
        }
    }

    [HarmonyPatch(typeof(Controller), "Jump", new Type[] { typeof(bool), typeof(bool) })]
    internal static class ControllerJumpPatch
    {
        private static void Prefix(Controller __instance, out float __state)
        {
            __state = 999f;
            if (__instance == null)
            {
                return;
            }
            CharacterInformation info = __instance.GetComponent<CharacterInformation>();
            if (info != null)
            {
                __state = info.sinceJumped;
            }
        }

        private static void Postfix(Controller __instance, float __state)
        {
            if (Plugin.Instance != null && Plugin.IsLocalController(__instance))
            {
                CharacterInformation info = __instance.GetComponent<CharacterInformation>();
                if (info == null || (__state > 0.08f && info.sinceJumped <= 0.08f))
                {
                    Plugin.Instance.EmitJump();
                }
            }
        }
    }

    [HarmonyPatch(typeof(Controller), "Throw")]
    internal static class ControllerThrowPatch
    {
        private static void Prefix(Controller __instance)
        {
            if (Plugin.Instance != null && Plugin.IsLocalController(__instance))
            {
                Plugin.Instance.EmitThrow();
            }
        }
    }

    [HarmonyPatch(typeof(PunchForce), "OnCollisionEnter")]
    internal static class PunchForceCollisionPatch
    {
        private static void Prefix(PunchForce __instance, out float __state)
        {
            __state = 0f;
            if (__instance == null)
            {
                return;
            }
            Fighting fighting = __instance.transform.root.GetComponent<Fighting>();
            if (fighting != null)
            {
                __state = fighting.counter;
            }
        }

        private static void Postfix(PunchForce __instance, Collision collision, float __state)
        {
            if (Plugin.Instance == null || __instance == null || collision == null || collision.transform == null)
            {
                return;
            }
            Controller attacker = __instance.transform.root.GetComponent<Controller>();
            if (!Plugin.IsLocalController(attacker) || __instance.unblockable)
            {
                return;
            }
            BlockHandler targetBlock = collision.transform.root.GetComponent<BlockHandler>();
            AimTarget aim = __instance.transform.root.GetComponentInChildren<AimTarget>();
            if (aim != null && Plugin.IsAttackBlocked(attacker, targetBlock, aim.transform.forward, true))
            {
                Fighting fighting = __instance.transform.root.GetComponent<Fighting>();
                if (fighting != null && __state >= 0f && fighting.counter < 0f)
                {
                    Plugin.Instance.EmitBlocked(fighting.weapon == null);
                }
            }
        }
    }

    [HarmonyPatch(typeof(ProjectileCollision), "HitObject")]
    internal static class ProjectileCollisionHitObjectPatch
    {
        private static void Prefix(ProjectileCollision __instance, RaycastHit hit)
        {
            if (Plugin.Instance == null || __instance == null || hit.rigidbody == null)
            {
                return;
            }
            BodyPart bodyPart = hit.rigidbody.GetComponent<BodyPart>();
            if (bodyPart == null)
            {
                return;
            }
            BlockHandler targetBlock = bodyPart.transform.root.GetComponent<BlockHandler>();
            Vector3 attackDirection = __instance.transform.forward;
            RayCastForward forward = __instance.GetComponent<RayCastForward>();
            Gravity gravity = __instance.GetComponent<Gravity>();
            if (forward != null && gravity != null)
            {
                attackDirection = (forward.speed * __instance.transform.forward + gravity.force * Vector3.down).normalized;
            }
            if (Plugin.IsAttackBlocked(__instance.damager, targetBlock, attackDirection, true))
            {
                Plugin.Instance.EmitBlocked(false);
            }
        }
    }

    [HarmonyPatch(typeof(ThrownWeapon), "Stick")]
    internal static class ThrownWeaponStickPatch
    {
        private static void Prefix(ThrownWeapon __instance, RaycastHit hit)
        {
            if (Plugin.Instance == null || __instance == null || hit.rigidbody == null)
            {
                return;
            }
            BodyPart bodyPart = hit.rigidbody.GetComponent<BodyPart>();
            if (bodyPart == null)
            {
                return;
            }
            BlockHandler targetBlock = bodyPart.transform.root.GetComponent<BlockHandler>();
            if (targetBlock != null && __instance.damager != null && targetBlock.GetComponent<Controller>() != __instance.damager)
            {
                Rigidbody rig = __instance.GetComponent<Rigidbody>();
                Vector3 attackDirection = rig != null && rig.velocity.sqrMagnitude > 0.01f ? rig.velocity.normalized : __instance.transform.forward;
                if (Plugin.IsAttackBlocked(__instance.damager, targetBlock, attackDirection, false))
                {
                    Plugin.Instance.EmitBlocked(false);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Fighting), "Attack")]
    internal static class FightingAttackPatch
    {
        private static void Prefix(Fighting __instance)
        {
            if (Plugin.Instance == null || __instance == null)
            {
                return;
            }
            Controller controller = __instance.GetComponent<Controller>();
            if (!Plugin.IsLocalController(controller))
            {
                return;
            }
            Weapon weapon = __instance.weapon;
            float weight = 0.45f;
            if (weapon != null)
            {
                if (weapon.isGun)
                {
                    weight = Mathf.Clamp01((weapon.recoil * 0.9f + weapon.torsoRecoil * 0.45f + weapon.screenShakeAmount * 1.15f) / 24f);
                }
                else
                {
                    weight = Mathf.Clamp01((weapon.screenShakeAmount + weapon.recoil * 0.2f + weapon.swingForceMultiplier * 2f) / 12f);
                }
            }
            Plugin.Instance.EmitAttack(weapon != null && weapon.isGun, weight);
        }
    }

    [HarmonyPatch(typeof(Fighting), "PickUpWeapon")]
    internal static class FightingPickupPatch
    {
        private static void Postfix(Fighting __instance)
        {
            if (Plugin.Instance == null || __instance == null)
            {
                return;
            }
            Controller controller = __instance.GetComponent<Controller>();
            if (Plugin.IsLocalController(controller))
            {
                Plugin.Instance.EmitPickup();
            }
        }
    }

    [HarmonyPatch(typeof(Controller), "OnKilledEnemy")]
    internal static class ControllerKillPatch
    {
        private static void Postfix(Controller __instance)
        {
            if (Plugin.Instance != null && Plugin.IsLocalController(__instance))
            {
                Plugin.Instance.EmitKill();
            }
        }
    }
}

