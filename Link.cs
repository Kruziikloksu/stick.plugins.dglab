using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Text;
using System.Net;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using QRCoder;

namespace StickPluginsDgLab
{
    internal static class Assets
    {
        internal static Stream Open(string name)
        {
            return typeof(Assets).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        }

        private static readonly Dictionary<string,Assembly> embedded = new Dictionary<string,Assembly>();

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            Assembly assembly;
            return embedded.TryGetValue(args.Name, out assembly) ? assembly : null;
        }

        internal static void LoadLibraries()
        {
            if (embedded.Count > 0) return;
            foreach (string name in new[] { "StickDg.Json.dll", "QRCoder.dll" })
            {
                using (var input = new BinaryReader(Open(name)))
                {
                    Assembly lib = Assembly.Load(input.ReadBytes((int)input.BaseStream.Length));
                    embedded.Add(lib.FullName,lib);
                }
            }
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        internal static byte[] Qr(string url)
        {
            using (var generator = new QRCodeGenerator())
            using (var code = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M))
            using (var png = new PngByteQRCode(code))
                return png.GetGraphic(6);
        }
    }

    internal sealed class LinkInfo
    {
        internal string Controller = "", App = "", Binding = "", Url = "", Name = "", Error = "";
        internal string DeviceType = "", Pressure = "";
        internal int Action = -1, Mask = 3, MutedMask;
        internal int Playable { get { return Mask & (Single ? 1 : 3) & ~MutedMask; } }
        internal bool Single { get { return DeviceType == "PANTHER_1"; } }
        internal bool Available(int channel) { return (!Single || channel==1) && (Mask & channel)!=0; }
        internal int Count, A = -1, B = -1, LimitA = -1, LimitB = -1;

        // The path/query contains the pairing secret. Only expose host and port in logs.
        internal static string Endpoint(string qr)
        {
            if(string.IsNullOrEmpty(qr))return "";
            string decoded=Uri.UnescapeDataString(qr);
            int start=decoded.IndexOf("ws://",StringComparison.OrdinalIgnoreCase);
            if(start<0)start=decoded.IndexOf("wss://",StringComparison.OrdinalIgnoreCase);
            Uri uri;
            return start>=0 && Uri.TryCreate(decoded.Substring(start),UriKind.Absolute,out uri)
                ? uri.Host+":"+uri.Port : "";
        }

        internal static int Level(JToken token)
        {
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)) return -1;
            double value = (double)token;
            return value >= 0 && value <= 200 ? (int)value : -1;
        }
    }

    internal interface ILink : IDisposable
    {
        LinkInfo Read(int index);
        void Refresh(string app);
        void Send(string binding, Output cmd);
        void StopOutput(string binding);
    }

    internal sealed class PulseQueueFullException : IOException
    {
        internal PulseQueueFullException() : base("Pulse queue full") { }
    }

    internal sealed class ChannelMutedException : IOException
    {
        internal ChannelMutedException() : base("Channel muted in App") { }
    }

    internal sealed class Output
    {
        internal int Channel, Mode, Value;
        internal string[] Frames;
        internal bool Immediate;
        internal bool Clear;
        internal bool RequiresActiveChannel { get { return Frames != null || (Mode != 0 && Value > 0); } }
        internal string Description
        {
            get { return (Channel == 1 ? "A " : "B ") +
                (Frames != null ? "pulse (" + Frames.Length + ")" : Clear ? "clear" : "strength"); }
        }
        internal bool TrySend(ILink source, string binding, ArmedChannels channels)
        {
            if (RequiresActiveChannel && !channels.Allows(Channel)) return false;
            try { source.Send(binding, this); }
            catch (ChannelMutedException)
            {
                if (!RequiresActiveChannel) throw;
                channels.Restrict(~Channel);
                return false;
            }
            return true;
        }

        internal static Output Reset(int channel) { return new Output { Channel = channel, Mode = 2 }; }
        internal static Output ClearChannel(int channel) { return new Output { Channel = channel, Clear = true }; }
    }

    internal sealed class HttpLink : ILink
    {
        private readonly string root, version;
        private readonly ManagedRelay relay;
        private int lastErrorSeq;

        internal HttpLink(string root, string version, ManagedRelay relay)
        {
            this.root = root;
            this.version = version;
            this.relay = relay;
        }

        private string Request(string path, JObject body = null)
        {
            if (relay != null && !relay.Running) throw new IOException("Relay exited. Check port and config.");
            var request = (HttpWebRequest)WebRequest.Create(root + "/dungeon_lab_" + path);
            string token = relay == null ? Environment.GetEnvironmentVariable("DGLAB_HTTP_TOKEN") : relay.Token;
            if (!string.IsNullOrEmpty(token)) request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = path.StartsWith("devices/") ? 6500 : 1200;
            if (body != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));
                request.Method = "POST";
                request.ContentType = "application/json";
                request.ContentLength = bytes.Length;
                using (Stream stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            }
            try
            {
                using (var response = request.GetResponse())
                using (var input = new StreamReader(response.GetResponseStream()))
                    return input.ReadToEnd();
            }
            catch (WebException ex)
            {
                using (var response = ex.Response as HttpWebResponse)
                {
                    if (response == null) throw;
                    int status = (int)response.StatusCode;
                    // Only an explicit refusal of this channel may leave the other channel running.
                    string code = response.Headers["X-DGLAB-Error"];
                    if (status == 409 && code == "channel_muted") throw new ChannelMutedException();
                    if (status == 429 && code == "queue_full") throw new PulseQueueFullException();
                    string reason;
                    switch (code)
                    {
                        case "expired_binding": reason = "Device changed"; break;
                        case "channel_unavailable": reason = "Accessory unavailable"; break;
                        case "pulse_length": reason = "Expected 1-3000 frames"; break;
                        case "pulse_format": reason = "Expected 16 hex digits per frame"; break;
                        case "frequency_range": reason = "Frequency outside 10-240"; break;
                        case "amplitude_range": reason = "Amplitude outside 0-100"; break;
                        case "queue_full": reason = "Too many pending pulses"; break;
                        case "limit": reason = "Check App intensity limit"; break;
                        case "sdk_error": reason = "SDK operation failed"; break;
                        case "invalid_json": reason = "Invalid command JSON"; break;
                        case "channel": case "device": case "strength": case "reset_only": case "target":
                            reason = "Invalid " + code; break;
                        default: reason = "Relay refused request"; break;
                    }
                    throw new IOException(reason + " (HTTP " + status + ")");
                }
            }
        }

        public LinkInfo Read(int index)
        {
            var d = JObject.Parse(Request("temp_client_info?protocol=" + version + "&index=" + index));
            if ((string)d["protocol"] != version) throw new IOException("Incompatible relay");
            int sequence = (int?)d["errorSeq"] ?? 0;
            bool changed = sequence != lastErrorSeq;
            lastErrorSeq = sequence;
            return new LinkInfo {
                DeviceType = (string)d["deviceType"] ?? "", Mask = (int?)d["channelMask"] ?? 3,
                MutedMask = (int?)d["mutedMask"] ?? 0,
                Pressure = (string)d["sensorPressure"] ?? "",
                Controller = (string)d["clientId"], App = (string)d["targetId"], Binding = (string)d["bindingId"],
                Url = (string)d["qrCode"], Count = (int)d["deviceCount"], Name = (string)d["deviceName"],
                A = LinkInfo.Level(d["strengthA"]), B = LinkInfo.Level(d["strengthB"]),
                LimitA = LinkInfo.Level(d["strengthLimitA"]), LimitB = LinkInfo.Level(d["strengthLimitB"]),
                Action = (int?)d["lastAction"] ?? -1, Error = changed ? (string)d["lastError"] ?? "" : ""
            };
        }

        public void Refresh(string app)
        {
            Request("devices/refresh?targetId=" + Uri.EscapeDataString(app), new JObject());
        }

        public void Send(string binding, Output cmd)
        {
            var body = new JObject { ["channel"] = cmd.Channel };
            string path = "clear";
            if (cmd.Frames != null)
            {
                path = "pulse";
                body["pulse"] = new JArray(cmd.Frames);
                body["immediate"] = cmd.Immediate;
            }
            else if (!cmd.Clear)
            {
                path = "strength";
                body["mode"] = cmd.Mode;
                body["value"] = cmd.Value;
            }
            Request(path + "_message?bindingId=" + binding, body);
        }

        public void StopOutput(string binding)
        {
            Request("stop?bindingId=" + binding, new JObject());
        }

        public void Dispose() { if (relay != null) relay.Dispose(); }
    }
}
