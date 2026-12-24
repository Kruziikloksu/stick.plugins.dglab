using System;
using System.IO;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace StickPluginsDgLab
{
    // Mono resolves component field types before Awake. Do not expose JToken or
    // a concrete type containing JToken fields on the component itself.
    internal interface IWaveLibrary : IDisposable
    {
        void Refresh();
        void Poll(Action<string> report);
        string Open();
        string Summary();
        string[] Resolve(string name, string fallback, int strength);
        DeathPool Death(string prefix, string selection);
    }

    internal static class WavePaths
    {
        internal static string LibraryFile()
        {
            string path = Environment.GetEnvironmentVariable("DGLAB_WAVE_FILE");
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "StickFightDG"), "waves.json");
            // The child service runs from a versioned directory, so pass an absolute path.
            return Path.GetFullPath(path);
        }
    }

    internal sealed class WaveLibrary : IWaveLibrary
    {
        private const int MaxBytes = 4194304;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string path;
        private readonly object sync = new object();
        private readonly JObject defaults, sources;
        private readonly JArray projects = new JArray();
        private readonly HashSet<string> eventKeys = new HashSet<string>(StringComparer.Ordinal);
        private volatile JObject snapshot = Empty();
        private DateTime? stamp;
        private int checking;
        private readonly string token = Guid.NewGuid().ToString("N");
        private volatile HttpListener listener;
        private string url;

        private static JObject Empty()
        {
            return new JObject {{"version",1},{"revision",""},{"items",new JObject()},{"sources",new JObject()},{"bindings",new JObject()}};
        }

        private static string Resource(string name)
        {
            using (var reader = new StreamReader(Assets.Open(name))) return reader.ReadToEnd();
        }

        internal WaveLibrary()
        {
            path = WavePaths.LibraryFile();
            var builtins = JObject.Parse(Resource("wave-defaults.json"));
            defaults = (JObject)builtins["items"];
            sources = (JObject)builtins["sources"];
            var config = JObject.Parse(Resource("wave-projects.json"));
            if ((int)config["version"] != 1) throw new IOException("Unsupported project configuration");
            foreach (JObject project in (JArray)config["projects"])
            {
                var events = (JObject)project["events"] ?? new JObject();
                foreach (var item in events.Properties())
                    if (!eventKeys.Add(item.Name)) throw new IOException("Duplicate event");
                foreach (var item in ((JObject)project["items"] ?? new JObject()).Properties())
                    defaults.Add(item.Name, item.Value);
                foreach (var item in ((JObject)project["sources"] ?? new JObject()).Properties())
                    sources.Add(item.Name, item.Value);
                projects.Add(new JObject { ["id"] = project["id"], ["name"] = project["name"], ["events"] = events });
            }
        }

        private static string BoundId(JObject lib, string name, string fallback)
        {
            return (string)lib["bindings"][name] ?? (string)lib["bindings"][name.Split('.')[0]]
                ?? (lib["items"][fallback] == null ? null : fallback);
        }

        public string[] Resolve(string name, string fallback, int strength)
        {
            JObject lib = snapshot;
            var id = BoundId(lib, name, fallback);
            if (id == null) return null;
            return WaveCodec.Scale((JArray)(lib["items"][id] ?? defaults[id])["raw"], strength);
        }

        private DeathWave Choice(JObject lib, string id)
        {
            if (id == null) return null;
            var wave = lib["items"][id] ?? defaults[id];
            var raw = (JArray)wave["raw"];
            return new DeathWave(id, (string)wave["label"]["cn"], (string)wave["label"]["en"],
                raw.Count, strength => WaveCodec.Scale(raw, strength));
        }

        private IEnumerable<DeathWave> Choices(JObject lib, string prefix)
        {
            foreach (var p in defaults.Properties())
                if (p.Name.StartsWith(prefix, StringComparison.Ordinal) || p.Name.StartsWith("game-", StringComparison.Ordinal))
                    yield return Choice(lib, p.Name);
            foreach (var p in ((JObject)lib["items"]).Properties())
                if (defaults[p.Name] == null) yield return Choice(lib, p.Name);
        }

        // Both callers run on Unity's main thread. Editor saves and background reloads
        // publish a new snapshot, even when the revision string on disk was reused.
        private JObject cachedSnapshot;
        private string cachedPrefix, cachedSelection;
        private DeathPool cachedPool;

        public DeathPool Death(string prefix, string selection)
        {
            var lib = snapshot;
            if (!ReferenceEquals(cachedSnapshot, lib) || prefix != cachedPrefix || selection != cachedSelection)
            {
                cachedPool = new DeathPool(Choices(lib, prefix), selection,
                    Choice(lib, BoundId(lib, "Death.A", "game-Death")),
                    Choice(lib, BoundId(lib, "Death.B", "game-Death")));
                cachedPrefix = prefix;
                cachedSelection = selection;
                cachedSnapshot = lib;
            }
            return cachedPool;
        }

        public string Summary()
        {
            var lib = snapshot;
            return ((JObject)lib["items"]).Count + " / " + ((JObject)lib["bindings"]).Count;
        }

        private JObject Parse(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)))
            {
                reader.DateParseHandling = DateParseHandling.None;
                reader.MaxDepth = 16;
                var lib = JObject.Load(reader, new JsonLoadSettings {DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                if (reader.Read()) throw new IOException();
                WaveCodec.Validate(lib,defaults,eventKeys);
                return lib;
            }
        }

        private JObject Read()
        {
            var file = new FileInfo(path);
            if (!file.Exists) return Empty();
            if (file.Length>MaxBytes) throw new IOException();
            using (var input=new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new StreamReader(input,Utf8)) return Parse(reader.ReadToEnd());
        }

        public void Refresh()
        {
            lock (sync)
            {
                var modified = File.GetLastWriteTimeUtc(path);
                if (stamp==modified) return;
                var next = Read();
                snapshot = next;
                stamp = modified;
            }
        }

        public void Poll(Action<string> report)
        {
            if (Interlocked.Exchange(ref checking,1)!=0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Refresh(); }
                catch (Exception) { report("Wave library unavailable. Keeping last valid version."); }
                finally { Interlocked.Exchange(ref checking,0); }
            });
        }

        private bool Save(JObject data)
        {
            lock(sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
                string file = path+".lock";
                using (FileStream gate=new FileStream(file, FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    try
                    {
                        if ((string)Read()["revision"]!=(string)data["revision"]) return false;
                        data["revision"]=Guid.NewGuid().ToString("N");
                        byte[] bytes=Utf8.GetBytes(data.ToString(Formatting.None));
                        if (bytes.Length>MaxBytes) throw new IOException();
                        File.WriteAllBytes(temp,bytes);
                        if (File.Exists(path)) File.Replace(temp,path,null);
                        else File.Move(temp,path);
                        snapshot=data;
                        stamp=File.GetLastWriteTimeUtc(path);
                        return true;
                    }
                    finally
                    {
                        gate.Close();
                        File.Delete(file);
                        File.Delete(temp);
                    }
                }
            }
        }

        public string Open()
        {
            if (listener!=null) return url;
            var probe = new TcpListener(IPAddress.Loopback,0);
            probe.Start();
            int port=((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var http = new HttpListener();
            string prefix="http://127.0.0.1:"+port+"/";
            http.Prefixes.Add(prefix);
            try { http.Start(); }
            catch { http.Close(); throw; }
            listener=http;
            url=prefix+"waves#"+token;
            new Thread(() => Listen(http)) {IsBackground=true,Name="DG-LAB editor"}.Start();
            return url;
        }

        private void Listen(HttpListener http)
        {
            while (http==listener)
            {
                try
                {
                    var context = http.GetContext();
                    ThreadPool.QueueUserWorkItem(delegate { Handle(context); });
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { if (http!=listener) break; }
                catch (InvalidOperationException) { break; }
            }
        }

        private void Handle(HttpListenerContext context)
        {
            var res=context.Response;
            var req=context.Request;
            try
            {
                string body;
                res.Headers["Cache-Control"]="no-store";
                res.Headers["X-Frame-Options"]="DENY";
                if (req.Url.AbsolutePath=="/waves" && req.HttpMethod=="GET")
                {
                    res.ContentType="text/html; charset=utf-8";
                    body=Resource("wave-editor.html");
                }
                else
                {
                    res.ContentType="application/json; charset=utf-8";
                    if (req.Url.AbsolutePath!="/api/waves" || req.Headers["Authorization"]!="Bearer "+token)
                    { res.StatusCode=403; return; }
                    if (req.HttpMethod=="GET")
                    {
                        lock(sync)
                        {
                            Refresh();
                            body="{\"service\":false,\"base\":"+defaults.ToString(Formatting.None)+
                                ",\"projects\":"+projects.ToString(Formatting.None)+
                                ",\"sources\":"+sources.ToString(Formatting.None)+
                                ",\"library\":"+snapshot.ToString(Formatting.None)+"}";
                        }
                    }
                    else if (req.HttpMethod=="PUT" && req.Headers["X-Wave-Edit"]=="1")
                    {
                        if (req.ContentLength64<1 || req.ContentLength64>MaxBytes) { res.StatusCode=413; return; }
                        JObject data;
                        try
                        {
                            using (var reader=new StreamReader(req.InputStream,Utf8)) data=Parse(reader.ReadToEnd());
                        }
                        catch (Exception) { res.StatusCode=422; return; }
                        if (!Save(data)) { res.StatusCode=409; return; }
                        body=data.ToString(Formatting.None);
                    }
                    else { res.StatusCode=405; return; }
                }
                byte[] buffer=Utf8.GetBytes(body);
                res.ContentLength64=buffer.Length;
                res.OutputStream.Write(buffer,0,buffer.Length);
            }
            catch (Exception) { try { res.StatusCode=409; } catch (Exception) { } }
            finally { try { res.Close(); } catch (Exception) { } }
        }

        public void Dispose()
        {
            var old=listener;
            listener=null;
            if (old!=null) old.Close();
        }
    }
}
