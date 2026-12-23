// Run from the Mod root with the .NET Framework compiler. No game or device needed.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using StickPluginsDgLab;

class GameChecks
{
    static int checks;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("Failed: " + label);
        checks++;
    }

    static void Main()
    {
        var budget=new PulseBudget();
        for(int i=0;i<100;i++) if(!budget.Take(i,false)) throw new Exception("Early rate limit");
        Check(!budget.Take(999,false) && budget.Take(999,true),"reserve room for replacement");
        Check(budget.Take(1100,false),"rolling window recovers");
        var armed=new ArmedChannels(3,"bind","app","COYOTE_030");
        Check(armed.Matches("bind","app","COYOTE_030"),"same target");
        Check(!armed.Matches("other","app","COYOTE_030"),"binding changed");
        Check(!armed.Matches("bind","another","COYOTE_030"),"different App");
        Check(!armed.Matches("bind","app","OVC_1"),"different device");
        Check(!armed.Matches("","","") && armed.Mask==3,"disconnected without losing switch");
        armed.Restrict(1);
        Check(armed.Allows(1) && !armed.Allows(2),"B mute");
        armed.Restrict(3);
        Check(armed.Mask==1,"no automatic reactivation");
        armed.Restrict(2);
        Check(armed.Mask==0,"all armed channels muted");
        Check(new ArmedChannels(3,"bind","app","COYOTE_030").Mask==3,"manual rearm");
        Check(EventRules.ChannelScale(100,0.8f,0.5f,true,true)==40,"independent A");
        Check(EventRules.ChannelScale(100,0.2f,0.5f,true,true)==10,"independent B");
        Check(EventRules.ChannelScale(100,1,1,false,true)==0,"disabled");
        Check(EventRules.ChannelScale(100,1,1,true,false)==0,"unavailable");
        Check(EventRules.Owns(true,false,1,0),"all local");
        Check(EventRules.Owns(true,false,1,2),"player two");
        Check(!EventRules.Owns(true,false,1,1),"wrong slot");
        Check(!EventRules.Owns(false,false,0,0),"remote");
        Check(!EventRules.Owns(true,true,0,0),"bot");
        Check(EventRules.Damage(80,77,false)==3,"actual damage");
        Check(EventRules.Damage(80,80,false)==0,"early return / network echo");
        Check(EventRules.Damage(80,0,true)==0,"fatal");
        Check(EventRules.Damage(80,85,false)==0,"healing");
        Check(EventRules.Damage(80,77,true)==0,"dead");
        Check(EventRules.Damage(80,float.NaN,false)==0,"bad report");
        Check(EventRules.Melee(false,0.35f,0),"punch");
        Check(!EventRules.Melee(false,0.1f,0.1f),"blocked input");
        Check(!EventRules.Melee(false,0,0),"cooldown");
        Check(!EventRules.Melee(true,0.5f,0),"gun");
        Check(EventRules.Jump(0.8f,0),"jump");
        Check(!EventRules.Jump(0.8f,0.8f),"failed jump");
        Check(!EventRules.Throw(false,false,false,false,false),"empty hand");
        Check(!EventRules.Throw(true,false,false,true,false),"discard");
        Check(!EventRules.Throw(false,true,false,true,true),"pending");
        Check(EventRules.Throw(false,true,true,true,false),"confirmed");
        Check(EventRules.Throw(false,false,false,true,false),"local");
        Check(EventRules.Scale(100,0,1)==0,"disabled");
        Check(EventRules.Scale(100,1,0)==0,"master off");
        Check(EventRules.Scale(100,0.5f,0.4f)==20,"compound scale");
        Check(EventRules.Scale(500,1,2)==100,"bounds");
        Check(EventRules.Scale(100,float.NaN,1)==0,"bad level");
        Console.WriteLine("Event rules: {0} checks", checks);

        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
        {
            string game=Environment.GetEnvironmentVariable("STICK_GAME_DIR");
            string file=new AssemblyName(e.Name).Name + ".dll";
            string path=Path.GetFullPath(Path.Combine("lib",file));
            if(!string.IsNullOrEmpty(game))
            {
                path=Path.Combine(game,"StickFight_Data/Managed",file);
                if(!File.Exists(path)) path=Path.Combine(game,"BepInEx/core",file);
            }
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Assembly plugin=Assembly.LoadFrom("bin/Release/net35/stick.plugins.dglab.dll");
        plugin.GetType("StickPluginsDgLab.Assets").GetMethod("LoadLibraries", BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        const BindingFlags Flags = BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static;
        // Exercise the released component's switch without creating a Unity scene or opening a socket.
        var component = plugin.GetType("StickPluginsDgLab.Plugin");
        var panel = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(component);
        var infoType = plugin.GetType("StickPluginsDgLab.LinkInfo");
        var state = Activator.CreateInstance(infoType, true);
        infoType.GetField("Binding",Flags).SetValue(state,"test");
        infoType.GetField("App",Flags).SetValue(state,"app");
        infoType.GetField("Error",Flags).SetValue(state,"App response timeout");
        component.GetField("info",Flags).SetValue(panel,state);
        var link = Activator.CreateInstance(plugin.GetType("StickPluginsDgLab.HttpLink"), Flags & ~BindingFlags.Static,
            null,new object[]{"http://127.0.0.1","v4",null},null);
        component.GetField("link",Flags).SetValue(panel,link);
        var selection = Activator.CreateInstance(plugin.GetType("StickPluginsDgLab.ArmedChannels"),Flags & ~BindingFlags.Static,
            null,new object[]{3,"test","app",""},null);
        component.GetField("channels",Flags).SetValue(panel,selection);
        Func<string,bool> has = key => (bool)component.GetProperty(key,Flags).GetValue(panel,null);
        Check(has("armed") && has("ReadyToSend"),"operation timeout does not disarm");
        component.GetField("readFailed",Flags).SetValue(panel,true);
        Check(has("armed") && !has("ReadyToSend"),"pause without losing switch");
        component.GetField("readFailed",Flags).SetValue(panel,false);
        Check(has("ReadyToSend"),"same binding resumes");
        infoType.GetField("Binding",Flags).SetValue(state,"changed");
        Check(has("armed") && !has("ReadyToSend"),"new target blocked");
        component.GetField("link",Flags).SetValue(panel,null);
        var work=component.GetField("work",Flags);
        work.SetValue(panel,Activator.CreateInstance(work.FieldType));
        component.GetMethod("EmergencyStop",Flags).Invoke(panel,null);
        Check(!has("armed") && !has("ReadyToSend"),"F9 disarms offline");
        Console.WriteLine("Output switch, recovery, changed target and stop OK");
        int patches=0;
        foreach (var t in plugin.GetTypes().Where(t=>t.Name.EndsWith("Patch")))
        {
            var attr=t.GetCustomAttributesData().Single(a=>a.Constructor.DeclaringType.Name=="HarmonyPatch");
            var args=attr.ConstructorArguments;
            Type owner=(Type)args[0].Value;
            var name=(string)args[1].Value;
            MethodInfo original;
            if(args.Count==3)
            {
                var signature=(System.Collections.Generic.IList<CustomAttributeTypedArgument>)args[2].Value;
                original=owner.GetMethod(name,Flags,null,signature.Select(x=>(Type)x.Value).ToArray(),null);
            }
            else original=owner.GetMethod(name,Flags);
            Check(original!=null,t.Name);
            foreach(var patch in t.GetMethods(Flags).Where(x=>x.Name=="Prefix" || x.Name=="Postfix"))
            foreach(var arg in patch.GetParameters())
            {
                if (arg.Name=="__state") continue;
                Type expected;
                if(arg.Name=="__instance") expected=owner;
                else if(arg.Name=="__result") expected=original.ReturnType;
                else if(arg.Name.StartsWith("___")) expected=owner.GetField(arg.Name.Substring(3),Flags).FieldType;
                else expected=original.GetParameters().Single(x=>x.Name==arg.Name).ParameterType;
                Check(expected==arg.ParameterType, t.Name+"."+arg.Name);
            }
            patches++;
        }
        Check(patches==13,"patch count");
        Console.WriteLine("Game assembly: {0} patch targets and parameter bindings OK",patches);
    }
}
