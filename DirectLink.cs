using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace StickPluginsDgLab
{
    internal sealed class DirectLink : ILink
    {
        private readonly object gate = new object();
        private readonly DirectSocket socket;
        private readonly Timer heartbeat;
        private readonly string controller = Guid.NewGuid().ToString();
        private readonly string url;
        private readonly bool v4;
        private string app = "", error = "", refresh = "";
        private int lastAction = -1;
        private readonly List<Device> devices = new List<Device>();
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();

        private sealed class Pending
        {
            internal long Deadline;
            internal string Label, Binding;
            internal int Channel, Duration;
        }

        // Only V4 pulse tasks queue behind earlier pulses on the same device and channel.
        // Clear/replacement retires old receipts. A late reply cannot affect a new session.
        private Pending Track(Device device, Output cmd, int duration)
        {
            int queued = 0, count = 0;
            if (cmd.Clear || duration > 0)
            {
                foreach (var id in new List<string>(pending.Keys))
                {
                    var task = pending[id];
                    if (task.Duration == 0 || task.Binding != device.Binding || task.Channel != cmd.Channel) continue;
                    if (cmd.Clear || cmd.Immediate) pending.Remove(id);
                    else
                    {
                        if (++count >= 128) throw new PulseQueueFullException();
                        queued += task.Duration;
                    }
                }
            }
            int timeout = duration == 0 ? 5000 : 8000 + (duration + queued) * 11 / 10;
            string label = cmd.Description;
            if (duration > 0) label += " " + duration + "ms + queue " + queued + "ms (wait " + timeout + "ms)";
            return new Pending { Channel = cmd.Channel, Binding = device.Binding, Duration = duration,
                Deadline = clock.ElapsedMilliseconds + timeout, Label = label };
        }

        private sealed class Device
        {
            internal string Slot, Name, Type="COYOTE_030", Binding = Guid.NewGuid().ToString("N");
            internal JObject Props = new JObject(), State = new JObject();
            internal bool Online
            {
                get { return (bool?)State["hasDevice"] != false &&
                    (Props["connectState"] == null || (string)Props["connectState"] == "connected"); }
            }
            internal int Mask
            {
                get
                {
                    if (Type=="PANTHER_1") return 1;
                    if (Type!="OVC_1") return 3;
                    return ((bool?)Props["channelAStatus"]==false ? 0 : 1) |
                           ((bool?)Props["channelBStatus"]==false ? 0 : 2);
                }
            }
            internal int MutedMask
            {
                get
                {
                    bool a = (bool?)State.SelectToken("channelA.isMuted") == true ||
                             (Type == "PANTHER_1" && (bool?)State["isMuted"] == true);
                    bool b = (bool?)State.SelectToken("channelB.isMuted") == true;
                    return Mask & ((a ? 1 : 0) | (b ? 2 : 0));
                }
            }
            internal int Limit(string letter)
            {
                if (Type=="PANTHER_1" && State["intensityMax"]!=null) return LinkInfo.Level(State["intensityMax"]);
                return LinkInfo.Level(State.SelectToken("channel" + letter + ".intensityMax"));
            }
            internal int Current(string letter) { return LinkInfo.Level(Props[Type=="PANTHER_1" ? "intensity" : "intensity" + letter]); }
        }

        // A VPN may own the default route without being reachable from a phone.
        internal static int LanRank(IPAddress ip)
        {
            if (ip.AddressFamily!=AddressFamily.InterNetwork) return 0;
            var b=ip.GetAddressBytes();
            if (b[0]==192 && b[1]==168) return 3;
            if (b[0]==10) return 2;
            if (b[0]==172 && b[1]>=16 && b[1]<=31) return 1;
            return 0;
        }

        internal static string ResolveHost(string host)
        {
            if (!string.IsNullOrEmpty(host))
            {
                if (Uri.CheckHostName(host)!=UriHostNameType.IPv4 && Uri.CheckHostName(host)!=UriHostNameType.Dns)
                    throw new ArgumentException("Set DirectHost to your LAN IPv4");
                return host;
            }
            IPAddress selected=null;
            int best=0;
            try
            {
                foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    int score=LanRank(ip);
                    if (score>best) { selected=ip; best=score; }
                }
            }
            catch (SocketException) { }
            if (best<3)
            {
                try
                {
                    using (var route = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                    {
                        route.Connect("192.0.2.1", 80);
                        var ip=((IPEndPoint)route.LocalEndPoint).Address;
                        if (LanRank(ip)>0 && LanRank(ip)>=best) selected=ip;
                    }
                }
                catch (SocketException) { }
            }
            if(selected==null) throw new InvalidOperationException("No LAN IPv4 found. Enter the PC's LAN IP before starting.");
            return selected.ToString();
        }

        internal DirectLink(string host, int port, string protocol)
        {
            v4 = protocol == "v4";
            host = ResolveHost(host);
            string path = v4 ? "/v4?tid=" + controller : "/" + controller;
            url = (v4 ? "https://dungeon-lab.cn/s/?v=1&action=socket&url=" :
                "https://www.dungeon-lab.com/app-download.php#DGLAB-SOCKET#") +
                Uri.EscapeDataString("ws://" + host + ":" + port + path);
            lock (gate)
                socket = new DirectSocket(port, path, Connected, Receive, Closed);
            heartbeat = new Timer(Heartbeat, null, 30000, 30000);
        }

        private void Write(object frame)
        {
            socket.Send(JsonConvert.SerializeObject(frame, Formatting.None));
        }

        private void V3(string type, string message)
        {
            Write(new { type, clientId = controller, targetId = app, message });
        }

        private void Connected()
        {
            lock (gate)
            {
                error = refresh = "";
                lastAction = -1;
                app = Guid.NewGuid().ToString();
                if (v4)
                {
                    Write(new { type = "hello", clientId = app });
                    Write(new { type = "controller_attached", clientId = controller });
                }
                else
                {
                    devices.Add(new Device { Slot = "v3", Name = "Coyote V3 link" });
                    Write(new { type = "bind", clientId = app, targetId = "", message = "targetId" });
                    V3("bind", "200");
                }
            }
        }

        private void Closed()
        {
            lock (gate) { app = ""; devices.Clear(); pending.Clear(); }
        }

        private void Heartbeat(object unused)
        {
            lock (gate)
            {
                if (app == "") return;
                try
                {
                    if (v4) Write(new { type = "heartbeat" });
                    else Write(new { type = "heartbeat", clientId = app, targetId = controller, message = "200" });
                }
                catch (Exception) { error = "Heartbeat failed"; }
            }
        }

        private void Receive(string text)
        {
            var frame = JObject.Parse(text);
            lock (gate)
            {
                string type = (string)frame["type"];
                if (!v4)
                {
                    if (type == "bind") { V3("bind", "200"); return; }
                    if (type == "break") throw new IOException("App left");
                    var message = (string)frame["message"] ?? "";
                    if (type == "msg" && message.Length == 10 && message.StartsWith("feedback-") && message[9] >= '0' && message[9] <= '9')
                        lastAction = message[9] - '0';
                    if (type != "msg" || !message.StartsWith("strength-", StringComparison.Ordinal)) return;
                    string[] parts = message.Substring(9).Split('+');
                    int[] levels = new int[4];
                    if (parts.Length != 4) return;
                    for (int i = 0; i < 4; i++)
                        if (!int.TryParse(parts[i], out levels[i]) || levels[i] < 0 || levels[i] > 200) return;
                    devices[0].Props = JObject.FromObject(new { intensityA = levels[0], intensityB = levels[1] });
                    devices[0].State = JObject.FromObject(new {
                        channelA = new { intensityMax = levels[2] }, channelB = new { intensityMax = levels[3] } });
                    return;
                }
                if (type == "ping") { Write(new { type = "pong" }); return; }
                var data = frame["data"] as JObject;
                if (type != "message" || data == null) return;
                if ((string)data["t"] == "resp")
                {
                    string id = (string)data["reqId"] ?? "";
                    Pending task;
                    if (!pending.TryGetValue(id, out task)) return;
                    pending.Remove(id);
                    if (task.Duration > 0 && !devices.Exists(d => d.Binding == task.Binding)) return;
                    if (data["error"] != null) error = task.Label + " rejected: " + (string)data["error"];
                    else if (id == refresh && data.SelectToken("result.devices") is JArray snapshot)
                    {
                        devices.Clear();
                        Add(snapshot);
                    }
                    return;
                }
                if ((string)data["t"] != "ev") return;
                switch ((string)data["ev"])
                {
                    case "custom.action":
                        int action = (int?)data["action"] ?? -1;
                        if (action >= 0 && action <= 9) lastAction = action;
                        break;
                    case "devices.snapshot":
                        devices.Clear();
                        Add(data["devices"] as JArray);
                        break;
                    case "devices.patch":
                        foreach (var id in data["removed"] as JArray ?? new JArray())
                            devices.RemoveAll(d => d.Slot == (string)id);
                        Add(data["added"] as JArray);
                        break;
                    case "slots.patch":
                        foreach (var item in data["slots"] as JArray ?? new JArray())
                        {
                            var device = devices.Find(d => d.Slot == (string)item["slotId"]);
                            if (device == null) continue;
                            bool online = device.Online;
                            var settings = new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace,
                                MergeNullValueHandling = MergeNullValueHandling.Merge };
                            device.Props.Merge(item["props"] as JObject, settings);
                            device.State.Merge(item["slotState"] as JObject, settings);
                            if (online != device.Online) device.Binding = Guid.NewGuid().ToString("N");
                        }
                        break;
                }
            }
        }

        private void Add(JArray items)
        {
            if (items == null) return;
            foreach (var item in items)
            {
                string slot = (string)item["slotId"], type = (string)item["type"];
                if (string.IsNullOrEmpty(slot)) continue;
                devices.RemoveAll(d => d.Slot == slot);
                if (devices.Count >= 32 || (type != "COYOTE_020" && type != "COYOTE_030" &&
                    type!="OVC_1" && type!="PANTHER_1" && type!="BMTR_1")) continue;
                devices.Add(new Device { Type=type, Slot = slot, Name = (string)item["name"] ?? type,
                    Props = item["props"] as JObject ?? new JObject(), State = item["slotState"] as JObject ?? new JObject() });
            }
        }

        public LinkInfo Read(int index)
        {
            lock (gate)
            {
                foreach (string id in new List<string>(pending.Keys))
                {
                    var task = pending[id];
                    if (task.Duration > 0 && !devices.Exists(d => d.Binding == task.Binding))
                        pending.Remove(id);
                    else if (task.Deadline < clock.ElapsedMilliseconds)
                    {
                        pending.Remove(id);
                        error = task.Label + ": App response timeout";
                    }
                }
                var list = devices.FindAll(d => d.Online && d.Type!="BMTR_1");
                var info = new LinkInfo { Controller = controller, App = app, Url = url, Count = list.Count, Error = error, Action = lastAction };
                var sensor = devices.Find(d => d.Online && d.Type=="BMTR_1");
                if (sensor!=null) info.Pressure = (string)sensor.Props["pressure"] ?? "";
                error = "";
                if (index >= 0 && index < list.Count)
                {
                    var d = list[index];
                    info.DeviceType = d.Type;
                    info.Mask = d.Mask;
                    info.MutedMask = d.MutedMask;
                    info.Binding = d.Binding;
                    info.Name = d.Name;
                    info.A = d.Current("A"); info.B = d.Current("B");
                    info.LimitA = d.Limit("A"); info.LimitB = d.Limit("B");
                }
                return info;
            }
        }

        public void Refresh(string clientId)
        {
            lock (gate)
            {
                if (!v4 || app == "" || clientId != app || pending.ContainsKey(refresh)) return;
                refresh = Guid.NewGuid().ToString("N");
                pending[refresh] = new Pending { Deadline = clock.ElapsedMilliseconds + 5000, Label = "devices.get" };
                Write(new { type = "message", data = new { t = "req", reqId = refresh, m = "devices.get" } });
            }
        }

        public void Send(string binding, Output cmd)
        {
            lock (gate)
            {
                var device = devices.Find(d => d.Binding == binding && d.Online);
                if (device == null) throw new IOException("Device changed");
                if(device.Type=="BMTR_1" || (device.Type=="PANTHER_1" && (cmd.Channel!=1 || cmd.Value%10!=0)))
                    throw new IOException("Unsupported device operation");
                if (cmd.RequiresActiveChannel && (device.Mask & cmd.Channel)==0)
                    throw new IOException("Accessory not connected");
                if (cmd.RequiresActiveChannel && (device.MutedMask & cmd.Channel)!=0)
                    throw new ChannelMutedException();
                string letter = cmd.Channel == 1 ? "A" : "B";
                int limit = device.Limit(letter), current = device.Current(letter);
                if (!cmd.Clear && cmd.Frames == null && cmd.Value > 0 && cmd.Mode != 0)
                {
                    if (limit < 0 || cmd.Value + (cmd.Mode == 1 ? current : 0) > limit ||
                        (cmd.Mode == 1 && current < 0)) throw new IOException("Check App limit");
                }
                if (!v4)
                {
                    if (cmd.Clear || cmd.Immediate) V3("msg", "clear-" + cmd.Channel);
                    if (cmd.Clear) return;
                    if (cmd.Frames == null)
                        V3("msg", "strength-" + cmd.Channel + "+" + cmd.Mode + "+" + cmd.Value);
                    else
                        for (int i = 0; i < cmd.Frames.Length; i += 100)
                        {
                            var batch = new string[Math.Min(100, cmd.Frames.Length - i)];
                            Array.Copy(cmd.Frames, i, batch, 0, batch.Length);
                            V3("msg", "pulse-" + letter + ":" + JsonConvert.SerializeObject(batch));
                        }
                    return;
                }

                var args = new JObject { ["s"] = device.Slot, ["c"] = cmd.Channel - 1 };
                int duration = 0;
                if (cmd.Frames != null)
                {
                    args["t"] = 0;
                    args["v"] = new JArray(cmd.Frames);
                    duration = 100 * cmd.Frames.Length;
                    args["d"] = duration;
                    args["im"] = cmd.Immediate;
                }
                else if (!cmd.Clear)
                {
                    if (cmd.Mode == 2 && cmd.Value != 0) throw new IOException("V4 only supports reset");
                    args["t"] = cmd.Mode == 2 ? 7 : 3;
                    args["v"] = cmd.Mode == 0 ? -cmd.Value : cmd.Value;
                }
                if (pending.Count >= 128 && cmd.Frames == null && !cmd.Clear && cmd.Mode != 2 &&
                    new List<Pending>(pending.Values).FindAll(t => t.Duration == 0).Count >= 128)
                    throw new IOException("Too many pending tasks");
                string id = Guid.NewGuid().ToString("N");
                pending[id] = Track(device, cmd, duration);
                Write(new { type = "message", data = new { t = "req", reqId = id,
                    m = cmd.Clear ? "device.op.clear" : "device.op", data = args } });
            }
        }

        public void StopOutput(string binding)
        {
            lock (gate)
            {
                var device = devices.Find(d => d.Binding == binding);
                if (device == null) return;
                try
                {
                    Send(binding, Output.ClearChannel(1));
                    if(device.Type!="PANTHER_1") Send(binding, Output.ClearChannel(2));
                    Send(binding, Output.Reset(1));
                    if(device.Type!="PANTHER_1") Send(binding, Output.Reset(2));
                }
                finally { device.Binding = Guid.NewGuid().ToString("N"); }
            }
        }

        public void Dispose()
        {
            heartbeat.Dispose();
            socket.Dispose();
            Closed();
        }
    }
}
