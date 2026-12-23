using System;
using System.Threading;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace StickPluginsDgLab
{
    public sealed partial class Plugin
    {
        private readonly List<Texture2D> surfaces = new List<Texture2D>();
        private GUIStyle window, title, label, muted, section, button, active, danger, card, rail, thumb;
        private int tab;
        private bool syncBusy, refreshStyles;
        private float saveAt = -1f, noticeUntil;
        private string addressDraft = "", portDraft = "", notice = "";
        private ConfigEntry<bool> chinese;
        private Font chineseFont;
        private static readonly string[] Modes = { "Official", "Direct", "Bundled", "External" };
        private static readonly string[] EventNames = {
            "受伤", "死亡", "近战", "射击", "跳跃", "攻击被挡", "拳击被挡", "投掷", "拾取", "击杀"
        };

        private string Tr(string cn, string en) { return chinese.Value && chineseFont != null ? cn : en; }

        private void ConfigurePanel()
        {
            chinese = Config.Bind("Panel", "Chinese", true, "Use Chinese if Microsoft YaHei is available.");
            try
            {
                if (Array.Exists(Font.GetOSInstalledFontNames(), f => f == "Microsoft YaHei" || f == "微软雅黑"))
                    chineseFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei","微软雅黑" }, 15);
            }
            catch (Exception) { chineseFont = null; }
            addressDraft = directHostConfig.Value;
            portDraft = servicePortConfig.Value.ToString();
            status = Tr("选择模式和协议，然后启动连接","Choose mode and protocol, then start");
            Config.SaveOnConfigSet = false;
            Config.SettingChanged += delegate { saveAt = Time.unscaledTime + 0.45f; };
        }

        private void FlushSettings(bool force = false)
        {
            if (saveAt < 0 || (!force && Time.unscaledTime < saveAt)) return;
            saveAt = -1;
            try { Config.Save(); }
            catch (Exception e) { AddLog("Cannot save configuration: " + e.Message); }
        }

        private void DisposePanel()
        {
            FlushSettings(true);
            if (qrTexture != null) Destroy(qrTexture);
            foreach (var surface in surfaces) Destroy(surface);
            surfaces.Clear();
            if (chineseFont != null) Destroy(chineseFont);
        }

        private Texture2D Fill(int rgb)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Ink(rgb));
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            surfaces.Add(tex);
            return tex;
        }

        private static Color Ink(int rgb)
        {
            return new Color((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1);
        }

        private GUIStyle TextStyle(int size, int color, bool bold = false)
        {
            var style = new GUIStyle(GUI.skin.label) {
                fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft, padding = new RectOffset(2,2,0,0),
                margin = new RectOffset(3,3,3,3), clipping = TextClipping.Clip, richText = false, wordWrap = false
            };
            if (chinese.Value && chineseFont != null) style.font = chineseFont;
            style.normal.textColor = Ink(color);
            return style;
        }

        private GUIStyle ButtonStyle(int bg, int hover, int fg)
        {
            var style = TextStyle(14, fg, true);
            style.padding = new RectOffset(8,8,3,3);
            style.alignment = TextAnchor.MiddleCenter;
            style.normal.background = Fill(bg);
            style.hover.background = Fill(hover);
            style.hover.textColor = Ink(fg);
            style.active.background = style.hover.background;
            style.active.textColor = Ink(fg);
            style.stretchWidth = true;
            return style;
        }

        private void Styles()
        {
            if (window != null) return;
            window = new GUIStyle { padding = new RectOffset(17,17,12,14) };
            window.normal.background = Fill(0x101720);
            card = new GUIStyle { padding = new RectOffset(10,10,7,7), margin = new RectOffset(3,3,4,4) };
            card.normal.background = Fill(0x1A2634);
            title = TextStyle(19,0xF4F7FA,true);
            section = TextStyle(14,0x64E2CE,true);
            label = TextStyle(14,0xE0E7F1);
            muted = TextStyle(13,0xA8BACE);
            button = ButtonStyle(0x29394E,0x3A516C,0xE3ECF8);
            active = ButtonStyle(0x61DCC4,0x87F1DC,0x08282A);
            danger = ButtonStyle(0xE55361,0xFF7580,0xFFFFFF);
            rail = new GUIStyle {fixedHeight=6, margin=new RectOffset(8,8,14,12),stretchWidth=true};
            rail.normal.background = Fill(0x42566C);
            thumb = new GUIStyle {fixedWidth=13,fixedHeight=18,overflow=new RectOffset(0,0,6,6)};
            thumb.normal.background = Fill(0x6EE7D0);
            thumb.hover.background = thumb.active.background = thumb.normal.background;
        }

        private void OnGUI()
        {
            if (!showGui) return;
            if (refreshStyles && Event.current.type == EventType.Layout)
            {
                foreach (var texture in surfaces) Destroy(texture);
                surfaces.Clear();
                window = null;
                refreshStyles = false;
            }
            Styles();
            var matrix = GUI.matrix;
            bool wasEnabled = GUI.enabled;
            var tint = GUI.color;
            try
            {
                GUI.color = Color.white;
                float zoom = Mathf.Min(1.25f, Mathf.Min(Screen.width / 605f, Screen.height / 710f));
                if (zoom <= 0) return;
                GUI.matrix = Matrix4x4.Scale(new Vector3(zoom, zoom, 1));
                windowRect.x = Mathf.Clamp(windowRect.x, 0, Screen.width / zoom - 570);
                windowRect.y = Mathf.Clamp(windowRect.y, 0, Screen.height / zoom - 674);
                windowRect.width = 570;
                windowRect.height = 674;
                windowRect = GUILayout.Window(884503, windowRect, DrawWindow, "", window);
            }
            finally { GUI.matrix = matrix; GUI.enabled = wasEnabled; GUI.color = tint; }
        }

        private bool Btn(string text, GUIStyle style = null, float width = 0, float height = 30)
        {
            return GUILayout.Button(text, style ?? button, GUILayout.Height(height),
                width > 0 ? GUILayout.Width(width) : GUILayout.ExpandWidth(true));
        }

        private void Note(string text)
        {
            notice = text;
            noticeUntil = Time.unscaledTime + 3;
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("STICK FIGHT   /   DG-LAB", title, GUILayout.Height(34));
            GUILayout.FlexibleSpace();
            GUILayout.Label(modeConfig.Value + "   " + Protocol.ToUpperInvariant(), muted, GUILayout.Height(34));
            if (chineseFont != null && Btn(chinese.Value ? "EN" : "中文", button, 52))
            {
                chinese.Value = !chinese.Value;
                refreshStyles = true;
            }
            if (Btn("X", button, 32)) showGui = false;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            string[] tabs = {Tr("连接与设备","Connection"),Tr("事件与倍率","Events"),Tr("测试与记录","Test & log")};
            for (int i = 0; i < tabs.Length; i++)
                if (Btn(tabs[i],tab == i ? active : button,172)) { tab=i; settingsScroll=Vector2.zero; }
            GUILayout.EndHorizontal();

            string phase = stopping ? Tr("停止中","Stopping") :
                readFailed ? Tr("重试中","Retrying") :
                armed && (!SameTarget || channels.Mask == 0) ? Tr("等待中","Waiting") :
                armed ? Tr("已启用","Armed") :
                starting ? Tr("准备中","Starting") : link == null ? Tr("未启动","Offline") :
                info.Binding != "" ? Tr("已就绪","Ready") : Tr("等待设备","Waiting");
            GUILayout.BeginHorizontal(card);
            GUILayout.Label(phase,section,GUILayout.Width(88),GUILayout.Height(24));
            GUILayout.Label(Time.unscaledTime < noticeUntil && !stopping ? notice : status, label, GUILayout.Height(24));
            GUILayout.EndHorizontal();
            settingsScroll = GUILayout.BeginScrollView(settingsScroll);
            if (tab == 0) DrawConnection();
            else if (tab == 1) DrawEvents();
            else DrawTests();
            GUILayout.EndScrollView();
            GUILayout.Space(5);
            GUILayout.BeginHorizontal();
            GUI.enabled = armed || (!readFailed && link != null && !stopping && !syncBusy && !string.IsNullOrEmpty(info.Binding)
                && info.Playable != 0 && intensityScaleConfig.Value > 0);
            if (Btn(armed ? Tr("禁用输出","Disable output") : Tr("启用输出","Enable output"),armed ? button : active,170,40))
            {
                if (armed) EmergencyStop();
                else ConfirmOutput();
            }
            GUI.enabled = ReadyToSend;
            if (Btn(Tr("清除任务","Clear tasks"),button,120,40)) ClearOutput();
            GUI.enabled = true;
            if (Btn(Tr("停止并归零   ","STOP   /   ") + stopKey.Value.MainKey,danger,0,40)) EmergencyStop();
            GUILayout.EndHorizontal();
            GUILayout.Label(Tr("隐藏面板不会停止输出。连接异常时请直接在 App 或设备上停止。","Hiding does not stop output. If disconnected, stop in the App."), muted,GUILayout.Height(22));
            GUI.DragWindow(new Rect(0,0,415,46));
        }

        private void ConfirmOutput()
        {
            if (readFailed || stopping || link == null || string.IsNullOrEmpty(info.Binding) || info.Playable == 0) return;
            DropWork();
            enabledConfig.Value = true;
            channels = new ArmedChannels(info.Playable, info.Binding, info.App, info.DeviceType);
            status = Tr("输出已启用   ","Output enabled   ") + info.Name;
            AddLog(status);
        }

        private void DrawConnection()
        {
            if (starting)
            {
                GUILayout.Label(Tr("正在后台解压并校验组件，请稍候。","Preparing and verifying the relay."),label);
                if (Btn(Tr("取消启动","Cancel"))) StopServer();
                return;
            }
            if (link == null)
            {
                GUILayout.Label(Tr("连接方式","Connection mode"),section,GUILayout.Height(30));
                GUILayout.BeginHorizontal();
                foreach (var mode in Modes)
                    if (Btn(mode,mode == modeConfig.Value ? active : button,126)) modeConfig.Value=mode;
                GUILayout.EndHorizontal();
                string hint;
                switch (modeConfig.Value)
                {
                    case "Official": hint=Tr("官方 Bun 中转服务和 SDK，首次启动会自动解压。","Official Bun relay and SDK. Extracts on first use."); break;
                    case "Direct": hint=Tr("游戏内 C# 直连单个 App，无需额外进程。","C# direct connection for one App. No child process."); break;
                    case "Bundled": hint=Tr("启动内置 Python 服务，支持 V3 和 V4 同时连接。","Bundled Python relay with both V3 and V4."); break;
                    default: hint=Tr("连接已有的自研 HTTP 服务。退出游戏时该服务会保留。","Connect to a running custom relay. It stays open on exit."); break;
                }
                GUILayout.Label(hint, muted, GUILayout.Height(30));
                GUILayout.BeginHorizontal(card);
                GUILayout.Label(Tr("协议","Protocol"),label,GUILayout.Width(100));
                if (Btn("V4",Protocol=="v4"?active:button)) protocolConfig.Value="v4";
                if (Btn("V3",Protocol=="v3"?active:button)) protocolConfig.Value="v3";
                GUILayout.EndHorizontal();
                if (Protocol=="v3") Toggle(legacyV3Qr,Tr("旧版 V3 二维码","Legacy V3 QR format"));
                GUILayout.BeginHorizontal(card);
                GUILayout.Label(Tr("端口","Port"),label,GUILayout.Width(44),GUILayout.Height(30));
                portDraft=GUILayout.TextField(portDraft,5,GUILayout.Width(75),GUILayout.Height(28));
                if (modeConfig.Value!="External")
                {
                    GUILayout.Label(Tr("局域网 IP（留空自动）","LAN IP (blank = auto)"),muted,GUILayout.Height(30));
                    addressDraft = GUILayout.TextField(addressDraft,64,GUILayout.Width(152),GUILayout.Height(28));
                }
                else GUILayout.Label(serviceHostConfig.Value,muted,GUILayout.Height(30));
                GUILayout.EndHorizontal();
                Toggle(autoStartServerConfig,Tr("下次进入游戏自动启动连接，输出仍需手动启用","Start with game. Output still needs manual enabling."));
                GUILayout.Space(12);
                if (Btn(Tr("启动连接","Start"),active,0,40))
                {
                    int port;
                    if(!int.TryParse(portDraft,out port) || port<1 || port>65535)
                        Note(Tr("端口范围为 1 到 65535","Choose a port between 1 and 65535"));
                    else
                    {
                        servicePortConfig.Value=port;
                        directHostConfig.Value=addressDraft.Trim();
                        StartServer();
                    }
                }
                GUILayout.Label(Tr("手机和电脑须在同一可信网络。请勿分享配对二维码。","Use a trusted LAN. Keep pairing codes private."),muted,GUILayout.Height(30));
                return;
            }

            GUILayout.BeginHorizontal();
            if (Btn(Tr("刷新二维码","Refresh QR"))) { info.Url=""; nextPoll=0; }
            GUI.enabled = !armed && !stopping && !syncBusy && Protocol=="v4" && info.App!="";
            if (Btn(Tr("同步设备","Sync devices"))) Sync();
            GUI.enabled = true;
            if (Btn(Tr("断开连接","Disconnect"))) StopServer();
            GUILayout.EndHorizontal();
            if (link == null) return;
            if (info.App == "" && qrTexture != null)
            {
                GUILayout.BeginHorizontal(card);
                GUILayout.Label(qrTexture,GUILayout.Width(228),GUILayout.Height(228));
                GUILayout.BeginVertical();
                GUILayout.Space(12);
                GUILayout.Label(Tr("用 App 扫码","Scan in the App"),title);
                GUILayout.Space(14);
                GUILayout.Label(pairEndpoint,section,GUILayout.Height(30));
                GUILayout.Label(Tr("确认手机能访问此地址","Check phone access to this LAN"),muted);
                GUILayout.Label(Tr("打开 Socket 控制","Open Socket control"),label);
                GUILayout.Label(Tr("连接设备并设置上限","Connect and set limits"),label);
                GUILayout.Label(Tr("核对通道后再启用输出","Check A/B before enabling"),label);
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
            }
            if (!string.IsNullOrEmpty(info.Pressure))
                GUILayout.Label(Tr("灵猫压力（只读）  ","BMTR pressure (read only)  ")+info.Pressure,label);
            if (info.Binding == "") return;
            GUILayout.BeginHorizontal(card);
            GUILayout.Label((index+1)+" / "+info.Count+"   "+info.Name, section, GUILayout.Height(30));
            GUI.enabled = info.Count>1 && !armed && !stopping;
            if (Btn(Tr("下一台设备","Next device"),button,136))
            {
                index=(index+1)%info.Count;
                info.Binding="";
                nextPoll=0;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (armed && !readFailed && info.Playable != 0 && (!SameTarget || channels.Mask != info.Playable))
            {
                string available = info.Playable == 3 ? "A+B" : info.Playable == 1 ? "A" : "B";
                if (Btn(Tr("确认当前设备与通道  ", "Confirm device and channels  ") + available, active))
                    ConfirmOutput();
            }
            DrawChannel(1,maxStrengthConfig);
            if(!info.Single) DrawChannel(2,maxStrengthB);
            Level(Tr("总倍率","Master"),intensityScaleConfig);
            GUILayout.Label(Tr("当前值 / 上限由 App 上报。问号表示还未收到数据。","App values show current / limit. ? means unknown."),muted);
            if (info.Action>=0) GUILayout.Label(Tr("上次 App 反馈   ","Last App action   ")+info.Action,section);
        }

        private void DrawChannel(int channel,ConfigEntry<int> target)
        {
            string name=channel==1?"A":"B";
            if(!info.Available(channel))
            {
                GUILayout.Label(name+Tr("    未接入配件","    No accessory"),muted);
                return;
            }
            DrawMeter(name,channel==1?info.A:info.B,channel==1?info.LimitA:info.LimitB);
            if ((info.MutedMask & channel) != 0)
                GUILayout.Label(name + Tr("    App 已静音，跳过此通道", "    Muted in App, skipped"), muted);
            else if (armed && (!SameTarget || !channels.Allows(channel)))
                GUILayout.Label(name + Tr("    确认通道后生效", "    Confirm channel to use"), muted);
            GUI.enabled=ReadyToSend;
            GUILayout.BeginHorizontal();
            if (Protocol=="v3")
            {
                int value=Mathf.Clamp(target.Value,0,200);
                GUILayout.Label(name+"   "+value,label,GUILayout.Width(70));
                int changed=Mathf.RoundToInt(GUILayout.HorizontalSlider(value,0,200,rail,thumb));
                if (value!=changed) target.Value=changed;
                if (Btn(Tr("应用","Apply"),button,100)) Adjust(channel,2,changed);
            }
            else
            {
                int step=info.Single?10:1;
                if (Btn(name+"   -"+step)) Adjust(channel,0,step);
                GUI.enabled = ReadyToSend && channels.Allows(channel);
                if (Btn(name+"   +"+step)) Adjust(channel,1,step);
                GUI.enabled = ReadyToSend;
                if (Btn(name+Tr("  归零","  Reset"))) Adjust(channel,2,0);
            }
            GUILayout.EndHorizontal();
            GUI.enabled=true;
        }

        private void DrawMeter(string name,int value,int limit)
        {
            GUILayout.BeginHorizontal(card);
            GUILayout.Label(name,title,GUILayout.Width(30),GUILayout.Height(26));
            var rect=GUILayoutUtility.GetRect(50,10,GUILayout.ExpandWidth(true));
            rect.y+=8;
            GUI.DrawTexture(rect,rail.normal.background);
            if (limit>0 && value>0)
            {
                rect.width*=Mathf.Clamp01((float)value/limit);
                GUI.DrawTexture(rect,active.normal.background);
            }
            GUILayout.Label("  "+(value<0?"?":value.ToString())+" / "+(limit<0?"?":limit.ToString()),label,GUILayout.Width(98));
            GUILayout.EndHorizontal();
        }

        private void Toggle(ConfigEntry<bool> entry,string text)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(text,label,GUILayout.Height(30));
            if (Btn(entry.Value ? Tr("开","On") : Tr("关","Off"),entry.Value ? active : button,64)) entry.Value=!entry.Value;
            GUILayout.EndHorizontal();
        }

        private void Level(string text,ConfigEntry<float> level)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(text,label,GUILayout.Width(112),GUILayout.Height(28));
            int current=Mathf.RoundToInt(level.Value*100);
            int next=Mathf.RoundToInt(GUILayout.HorizontalSlider(current,0,100,rail,thumb));
            GUILayout.Label(current+"%",muted,GUILayout.Width(48),GUILayout.Height(28));
            if (Btn("- ",button,34,25)) next=current-1;
            if (Btn("+",button,34,25)) next=current+1;
            if (Btn(Tr("还原","Reset"),button,64,25)) level.Value=(float)level.DefaultValue;
            else if (next!=current) level.Value=Mathf.Clamp(next,0,100)/100f;
            if (level==intensityScaleConfig && current>0 && level.Value<=0 && ReadyToSend) ClearOutput();
            GUILayout.EndHorizontal();
        }

        private void DrawEvents()
        {
            GUILayout.BeginHorizontal(card);
            if (Btn(Tr("打开波形工作台","Wave editor"),active,185))
            {
                try { Application.OpenURL(waves.Open()); }
                catch (Exception e) { AddLog("Editor unavailable: " + e.Message); }
            }
            GUILayout.Label(Tr("已保存 / 事件绑定    ","Saved / bindings    ")+waves.Summary(),label,GUILayout.Height(30));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal(card);
            GUILayout.Label(Tr("本地玩家","Local player"),label,GUILayout.Width(100));
            GUI.enabled=!armed && !stopping;
            for (int i=0;i<=4;i++)
                if (Btn(i==0?Tr("全部","All"):"P"+i,i==SelectedPlayer?active:button)) selectedPlayer.Value=i;
            GUI.enabled=true;
            GUILayout.EndHorizontal();
            Level(Tr("总倍率","Master"),intensityScaleConfig);
            Toggle(clearBeforePulseConfig,Tr("新波形替换同通道的已有波形","Replace previous pulse"));
            Toggle(randomDeathPresetConfig,Tr("死亡时随机播放两段预设","Two random death presets"));
            GUILayout.Label(Tr("每个事件可独立开关 A / B。波形在工作台分配。","Toggle A / B per event. Assign waves in the editor."),section);
            foreach(var effect in orderedEffects)
            {
                GUILayout.BeginVertical(card);
                GUILayout.Label(Tr(EventNames[(int)effect.Trigger],effect.Label),section);
                EventChannel("A",effect.EnableA,effect.Level);
                EventChannel("B",effect.EnableB,effect.LevelB);
                GUILayout.EndVertical();
            }
        }

        private void EventChannel(string channel,ConfigEntry<bool> on,ConfigEntry<float> level)
        {
            GUILayout.BeginHorizontal();
            if(Btn(channel+"  "+(on.Value?Tr("开","On"):Tr("关","Off")),on.Value?active:button,82))
                on.Value=!on.Value;
            GUI.enabled=on.Value;
            int value=Mathf.RoundToInt(level.Value*100);
            int next=Mathf.RoundToInt(GUILayout.HorizontalSlider(value,0,100,rail,thumb));
            GUILayout.Label(value+"%",muted,GUILayout.Width(48),GUILayout.Height(28));
            if(Btn("-",button,32,25)) next=value-1;
            if(Btn("+",button,32,25)) next=value+1;
            if(Btn(Tr("还原","Reset"),button,62,25)) level.Value=(float)level.DefaultValue;
            else if(next!=value) level.Value=Mathf.Clamp(next,0,100)/100f;
            GUI.enabled=true;
            GUILayout.EndHorizontal();
        }

        private void DrawTests()
        {
            GUILayout.Label(Tr("测试会向当前设备发送真实指令","Tests send live output to the selected device"),section,GUILayout.Height(26));
            GUILayout.Label(latestEvent,label,GUILayout.Height(25));
            for (int i=0;i<orderedEffects.Count;i+=2)
            {
                GUILayout.BeginHorizontal();
                for (int j=i;j<i+2;j++)
                {
                    var effect=orderedEffects[j];
                    GUI.enabled=Enabled && effect.Active(channels);
                    if (Btn(Tr(EventNames[j],effect.Label)+"   /   "+effect.Count,button,245))
                        Play(effect.Trigger,effect.Trigger==Trigger.Damage?10:0.5f,false,true);
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled=Enabled && effects[Trigger.Damage].Active(channels);
            if (Btn(Tr("测试受伤   35 HP","Test damage   35 HP"))) Play(Trigger.Damage,35,false,true);
            GUI.enabled=true;
            GUILayout.Label(Tr("数字为游戏触发次数，不含手动测试","Counts exclude manual tests"),muted);
            GUILayout.BeginVertical(card);
            var logStyle = new GUIStyle(muted) { wordWrap = true };
            for (int i=logs.Count-1;i>=0;i--) GUILayout.Label(logs[i],logStyle);
            GUILayout.EndVertical();
        }

        private void Sync()
        {
            var source=link;
            string app=info.App;
            syncBusy=true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string message;
                try { source.Refresh(app); message="Device sync requested"; }
                catch (Exception ex) { message="Sync failed: "+ex.Message; }
                EnqueueMainThread(delegate { syncBusy=false; if (link==source) Note(message); });
            });
        }
    }
}
