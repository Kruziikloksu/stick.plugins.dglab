using System;
using System.Reflection;
using System.Runtime.CompilerServices;
class MonoCheck
{
    const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static int Main(string[] args)
    {
        try
        {
            var dll=Assembly.LoadFile(args[0]);
            bool early=false;
            AppDomain.CurrentDomain.AssemblyResolve += (o,a)=>{
                if(a.Name.StartsWith("StickDg.Json") || a.Name.StartsWith("QRCoder")) early=true;
                return null;
            };
            var plugin=dll.GetType("StickPluginsDgLab.Plugin",true);
            Console.WriteLine("Plugin: "+plugin.FullName);
            foreach (var f in plugin.GetFields(All)) if (f.FieldType == null) throw new TypeLoadException(f.Name);
            var awake=plugin.GetMethod("Awake",All);
            Console.WriteLine("JIT Awake");
            RuntimeHelpers.PrepareMethod(awake.MethodHandle);
            if(early) throw new Exception("Dependency requested before bootstrap");
            var assets=dll.GetType("StickPluginsDgLab.Assets",true);
            assets.GetMethod("LoadLibraries",All).Invoke(null,null);
            Console.WriteLine("Loaded embedded libraries");
            var direct=dll.GetType("StickPluginsDgLab.DirectLink",true);
            var ip=(string)direct.GetMethod("ResolveHost",All).Invoke(null,new object[]{""});
            Console.WriteLine("Automatic host: "+ip);
            var library=dll.GetType("StickPluginsDgLab.WaveLibrary",true);
            using(var waves=(IDisposable)Activator.CreateInstance(library,true)){
                Console.WriteLine("WaveLibrary created");
                library.GetMethod("Refresh",All).Invoke(waves,null);
                int count=(int)library.GetProperty("PresetCount",All).GetValue(waves,null);
                if(count!=24) throw new Exception("Expected 24 Coyote presets");
                Console.WriteLine("Presets: "+count);
                Console.WriteLine("QR bytes: "+((byte[])assets.GetMethod("Qr",All).Invoke(null,new object[]{"test"})).Length);
            }
            Console.WriteLine("Assembly types: "+dll.GetTypes().Length);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
    }
}
