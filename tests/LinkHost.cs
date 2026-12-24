// Load only the released DLL, without Unity, BepInEx or adjacent dependencies.
using System;
using System.IO;
using System.Reflection;
using System.Threading;

class LinkHost
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly dll;
    static Type T(string name) { return dll.GetType("StickPluginsDgLab." + name, true); }
    static object New(string name, params object[] args) { return Activator.CreateInstance(T(name), All & ~BindingFlags.Static, null, args, null); }
    static object Call(object target, string name, params object[] args)
    {
        return (target == null ? T("Assets") : target.GetType()).GetMethod(name, All).Invoke(target, args);
    }
    static string Get(object target, string name) { return target.GetType().GetField(name, All).GetValue(target).ToString(); }

    static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception e)
        {
            while (e != null) { Console.Error.WriteLine(e.GetType().Name + ": " + e.Message); e=e.InnerException; }
            Environment.ExitCode=1;
        }
    }
    static void VerifyResource(string resource,string filename)
    {
        using (var hash=System.Security.Cryptography.SHA256.Create())
        using (var embedded=dll.GetManifestResourceStream(resource))
        using (var disk=File.OpenRead(Path.Combine("deps/dg-lab-server",filename)))
        {
            if (BitConverter.ToString(hash.ComputeHash(embedded))!=BitConverter.ToString(hash.ComputeHash(disk)))
                throw new Exception("Stale resource: "+resource+". Rebuild with dotnet build -c Release -t:Rebuild");
        }
    }

    static void Run(string[] args)
    {
        dll = Assembly.LoadFile(Path.GetFullPath(args[0]));
        Call(null, "LoadLibraries");
        if (args[1]=="resources")
        {
            VerifyResource("relay.exe","simple-custom-dg-lab-server.exe");
            VerifyResource("official.exe.gz","official.exe.gz");
            VerifyResource("wave-defaults.json","defaults.json");
            VerifyResource("wave-editor.html","index.html");
            VerifyResource("config.toml","config.toml");
            Console.WriteLine("Bundled files verified");
            return;
        }
        if (args[1] == "editor")
        {
            using (var library=(IDisposable)New("WaveLibrary"))
            {
                Console.WriteLine(Call(library,"Open"));
                string read;
                while ((read=Console.ReadLine())!=null && read.StartsWith("read"))
                {
                    if (read.StartsWith("readDeath "))
                    {
                        // Do not refresh here. Saving through the editor must invalidate the picker itself.
                        var pool=Call(library,"Death","preset-",read.Substring(10));
                        var draw=Call(pool,"Draw",new Random(42),3);
                        var a=(string[])Call(pool,"Render",draw,true,50);
                        var b=(string[])Call(pool,"Render",draw,false,100);
                        var groups=(Array)pool.GetType().GetField("Groups",All).GetValue(pool);
                        var users=(System.Collections.IList)groups.GetValue(1);
                        string label=users.Count==0?"-":Get(users[0],"English");
                        Console.WriteLine(label+" "+(a==null?"-":a.Length+":"+a[0])+" "+(b==null?"-":b.Length+":"+b[0]));
                        continue;
                    }
                    Call(library,"Refresh");
                    var wave=(string[])Call(library,"Resolve",read=="read" ? "Shoot.A":"Shoot.B","game-Shoot",50);
                    Console.WriteLine(wave==null ? "-" : wave[0]);
                }
            }
            return;
        }
        int port = int.Parse(args[1]);
        string lan=Environment.GetEnvironmentVariable("DGLAB_TEST_LAN");
        string host=string.IsNullOrEmpty(lan)?"127.0.0.1":"";
        object link;
        if (args.Length >= 4)
        {
            var relay = New("ManagedRelay", args[3], port, args[2], host, args.Length == 5);
            if (args.Length == 4)
            {
                var options=relay.GetType().GetField("options",All).GetValue(relay);
                var env=options.GetType().GetProperty("EnvironmentVariables").GetValue(options,null);
                var file=(string)env.GetType().GetProperty("Item").GetValue(env,new object[]{"DGLAB_WAVE_FILE"});
                var project=(string)env.GetType().GetProperty("Item").GetValue(env,new object[]{"DGLAB_WAVE_PROJECTS"});
                if (!File.Exists(project) || !File.ReadAllText(project).Contains("game-Shoot"))
                    throw new Exception("Missing project configuration");
                using (var waves=(IDisposable)New("WaveLibrary"))
                {
                    if (!Path.IsPathRooted(file) || file!=Get(waves,"path"))
                        throw new Exception("Bundled service must share the Mod's absolute library path");
                }
            }
            Call(relay, "Start");
            link = New("HttpLink", "http://127.0.0.1:" + Get(relay,"ApiPort"), args[2], relay);
        }
        else link = New("DirectLink", host, port, args[2]);
        try
        {
            object info = null;
            for (int i=0; i<60; i++)
            {
                try { info = Call(link,"Read",0); break; }
                catch { if (i == 59) throw; Thread.Sleep(200); }
            }
            string url = Get(info,"Url");
            string address=(string)T("LinkInfo").GetMethod("Endpoint",All).Invoke(null,new object[]{url});
            if(address!=(string.IsNullOrEmpty(lan)?"127.0.0.1":lan)+":"+port)
                throw new Exception("Unexpected QR endpoint: "+address);
            byte[] png = (byte[]) Call(null,"Qr",url);
            if (png.Length < 200 || png[0]!=137) throw new Exception("Bad QR");
            Console.WriteLine(url);
            string saved = "";
            object armed = null;
            while (true)
            {
                string line = Console.ReadLine();
                if (line == null || line == "exit") break;
                info = Call(link,"Read",0);
                string binding = Get(info,"Binding");
                if (line=="flood")
                {
                    var output=New("Output");
                    T("Output").GetField("Channel",All).SetValue(output,1);
                    var frames=new string[10];
                    for(int i=0;i<frames.Length;i++) frames[i]="0A0A0A0A00000000";
                    T("Output").GetField("Frames",All).SetValue(output,frames);
                    // Accumulate 128 outstanding tasks, staying below the relay's 120 messages/s.
                    for(int i=0;i<128;i++)
                    {
                        Call(link,"Send",binding,output);
                        Thread.Sleep(16);
                    }
                    try { Call(link,"Send",binding,output); throw new Exception("Expected full queue"); }
                    catch(TargetInvocationException ex) { Console.WriteLine(ex.InnerException.GetType().Name); }
                }
                if (line=="health") Console.WriteLine(Get(info,"Error")==""?"ok":Get(info,"Error"));
                if (line.StartsWith("silent "))
                {
                    var parts=line.Split(' ');
                    var frames=new string[int.Parse(parts[2])];
                    for (int i=0;i<frames.Length;i++) frames[i]="0A0A0A0A00000000";
                    var output=New("Output");
                    T("Output").GetField("Channel",All).SetValue(output,int.Parse(parts[1]));
                    T("Output").GetField("Frames",All).SetValue(output,frames);
                    T("Output").GetField("Immediate",All).SetValue(output,parts.Length>3);
                    Call(link,"Send",binding,output);
                }
                if (line == "save") { saved = binding; Console.WriteLine("saved"); }
                if (line == "expired") Console.WriteLine(binding.Length > 0 && binding != saved ? "new" : "old");
                if (line == "sync") Call(link,"Refresh",Get(info,"App"));
                if (line == "qr") Console.WriteLine(Get(info,"Url"));
                if (line == "state") Console.WriteLine(Get(info,"Count")+" "+Get(info,"A")+" "+Get(info,"LimitA"));
                if (line=="device") Console.WriteLine(Get(info,"DeviceType")+" "+Get(info,"Mask")+" "+Get(info,"Pressure"));
                if (line=="arm" || line=="route")
                {
                    int playable=(int)Call(info,"get_Playable");
                    if (line=="arm") armed=New("ArmedChannels",playable,binding,Get(info,"App"),Get(info,"DeviceType"));
                    else Call(armed,"Restrict",playable);
                    Console.WriteLine(Get(info,"MutedMask")+" "+Call(armed,"get_Mask"));
                }
                if (line=="damage" || line=="invalid")
                {
                    // The desktop host runs without Unity. In game Mono use the actual 35 HP generator.
                    string[] frames = new[]{"5C5C5C5C54545454","6060606051515151"};
                    if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STICK_GAME_DIR")))
                        frames=(string[])T("Plugin").GetMethod("WaveBurst",All).Invoke(null,new object[]{84,92,2});
                    if (line=="invalid") frames=new[]{"090A0A0A00000000"};
                    int sent=0;
                    for(int channel=1;channel<=2;channel++)
                    {
                        var output=New("Output");
                        T("Output").GetField("Channel",All).SetValue(output,channel);
                        T("Output").GetField("Frames",All).SetValue(output,frames);
                        try
                        {
                            if ((bool)Call(output,"TrySend",link,binding,armed)) sent|=channel;
                        }
                        catch (TargetInvocationException ex)
                        {
                            if (line!="invalid") throw;
                            Console.WriteLine(ex.InnerException.Message);
                            break;
                        }
                    }
                    if (line=="damage") Console.WriteLine(sent);
                }
                if (line == "pulse" || line=="pulseB")
                {
                    var output = New("Output");
                    T("Output").GetField("Channel",All).SetValue(output,line=="pulseB"?2:1);
                    T("Output").GetField("Frames",All).SetValue(output,new string[]{"0A0A0A0A00000000"});
                    Call(link,"Send",binding,output);
                }
                if (line == "stop") Call(link,"StopOutput",binding);
            }
        }
        finally { ((IDisposable)link).Dispose(); }
    }
}
