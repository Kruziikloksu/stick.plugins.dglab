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
                foreach (string prefix in new[]{"preset-","ovc-","panther-"}){
                    var pool=library.GetMethod("Death",All).Invoke(waves,new object[]{prefix,"official"});
                    int count=(int)pool.GetType().GetProperty("Count",All).GetValue(pool,null);
                    if(count!=(prefix=="preset-"?24:20)) throw new Exception("Wrong preset count for "+prefix);
                    var draw=pool.GetType().GetMethod("Draw",All).Invoke(pool,new object[]{new Random(1),2});
                    var frames=(string[])pool.GetType().GetMethod("Render",All).Invoke(pool,new object[]{draw,true,50});
                    if(frames.Length==0) throw new Exception("No death frames");
                    var change=pool.GetType().GetMethod("Change",All);
                    var groups=(Array)pool.GetType().GetField("Groups",All).GetValue(pool);
                    var presets=(System.Collections.IList)groups.GetValue(0);
                    var games=(System.Collections.IList)groups.GetValue(2);
                    if(games.Count!=12 || presets.Count!=count) throw new Exception("Missing wave groups");
                    var rest=(string)change.Invoke(pool,new object[]{0,presets[0],false});
                    if(rest.Split(',').Length!=count-1) throw new Exception("Uncheck one preset");
                    var empty=(string)change.Invoke(pool,new object[]{0,null,false});
                    if(empty!="") throw new Exception("Clear preset group");
                    var mixed=(string)change.Invoke(pool,new object[]{2,games[0],true});
                    var updated=library.GetMethod("Death",All).Invoke(waves,new object[]{prefix,mixed});
                    if((int)pool.GetType().GetProperty("Count",All).GetValue(updated,null)!=count+1)
                        throw new Exception("Mixed pool lost presets");
                    var gameOnly=(string)change.Invoke(updated,new object[]{0,null,false});
                    if(gameOnly.IndexOf("game-")!=0 || gameOnly.Contains(",")) throw new Exception("Clear across groups");
                    var restored=library.GetMethod("Death",All).Invoke(waves,new object[]{prefix,"official"});
                    if((int)pool.GetType().GetProperty("Count",All).GetValue(restored,null)!=count)
                        throw new Exception("Reset pool");
                    Console.WriteLine(prefix+" presets: "+count+"; mixed selections, clear and reset OK");
                }
                Console.WriteLine("QR bytes: "+((byte[])assets.GetMethod("Qr",All).Invoke(null,new object[]{"test"})).Length);
            }
            Console.WriteLine("Assembly types: "+dll.GetTypes().Length);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
    }
}
