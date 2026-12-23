using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace StickPluginsDgLab
{
    // The runtime accepts only a frame sequence that can be reproduced from its editor data.
    internal static class WaveCodec
    {
        private static void Check(bool ok)
        {
            if (!ok) throw new FormatException("Invalid waveform");
        }

        private static int Number(JToken token, int min, int max)
        {
            Check(token != null && token.Type == JTokenType.Integer);
            int n=(int)token;
            Check(n>=min && n<=max);
            return n;
        }

        private static void Fields(JObject obj, string fields)
        {
            foreach (var p in obj.Properties()) Check(fields.Contains(" " + p.Name + " ") && !p.Name.Contains(" "));
        }

        private static int[] Interpolate(JArray points)
        {
            Check(points.Count>0 && points.Count<=12000);
            int[] output = new int[points.Count];
            int left = -1;
            double a = 0;
            for (int i=0; i<points.Count; i++)
            {
                if (points[i].Type == JTokenType.Null) continue;
                Check(points[i].Type == JTokenType.Float || points[i].Type == JTokenType.Integer);
                double b=(double)points[i];
                Check(b>=0 && b<=100);
                for (int j=left+1; j<=i; j++)
                {
                    double y = left<0 || j==i ? b : a+(b-a)*(j-left)/(i-left);
                    output[j]=(int)Math.Floor(y);
                }
                left=i;
                a=b;
            }
            for (int j=left+1; j<points.Count; j++) output[j]=(int)Math.Floor(a);
            return output;
        }

        private static int Encode(int n)
        {
            return n<=100 ? n : n<=600 ? 100+(n-100)/5 : 200+(n-600)/10;
        }

        private static void Section(JObject s, List<int> periods, List<int> amps)
        {
            Fields(s, " start end mode step points duration frequencies ");
            int start=Number(s["start"],10,1000), end=Number(s["end"],10,1000);
            int mode=Number(s["mode"],0,4), step=Number(s["step"],25,100);
            Check(step==25 || step==50 || step==100);
            int[] values=Interpolate((JArray)s["points"]);
            int span=step/25, cycle=values.Length*span;
            int repeat=(Number(s["duration"],25,300000)+cycle*25-1)/(cycle*25);
            int count=repeat*cycle;
            Check(amps.Count+count<=12000);
            var frequencies=s["frequencies"] as JArray;
            if (mode==0) Check(frequencies!=null && frequencies.Count==values.Length);
            if (frequencies!=null) foreach (var f in frequencies) Number(f,10,1000);
            else Check(s["frequencies"]==null || s["frequencies"].Type==JTokenType.Null);
            for (int i=0; i<count; i++)
            {
                int point=i/span%values.Length;
                // Section ramps share the endpoint of one unit with the beginning of the next.
                int turn=i/cycle, edge=values.Length-1;
                int n=0, intervals=1;
                if (mode==2 && edge>0) { n=turn*edge+point; intervals=repeat*edge; }
                else if (mode==3) { n=point; intervals=edge; }
                else if (mode==2 || mode==4) { n=turn; intervals=repeat-1; }
                int period=mode==0 ? (int)frequencies[point] :
                    start+(int)Math.Floor((double)(end-start)*n/Math.Max(1,intervals));
                periods.Add(Encode(period));
                amps.Add(values[point]);
            }
        }

        private static void Verify(JObject wave, JObject source)
        {
            Fields(wave," label raw ");
            var label=(JObject)wave["label"];
            Fields(label," cn en ");
            foreach (string language in new[] {"cn","en"})
                Check(label[language].Type==JTokenType.String && ((string)label[language]).Length>0 &&
                    ((string)label[language]).Length<=60);
            var frames=(JArray)wave["raw"];
            Check(frames.Count>0 && frames.Count<=3000);
            // SDK entries are sufficient on their own. Sources are only present for editable projects.
            for (int i=0;i<frames.Count;i++)
            {
                Check(frames[i].Type==JTokenType.String);
                string raw=(string)frames[i];
                Check(Regex.IsMatch(raw,@"\A[0-9A-Fa-f]{16}\z"));
                for (int j=0;j<16;j+=2)
                {
                    int value=int.Parse(raw.Substring(j,2),NumberStyles.HexNumber);
                    Check(j<8 ? value>=10 && value<=240 : value<=100);
                }
                frames[i]=raw.ToUpperInvariant();
            }
            if (source==null) return;
            Fields(source," rest sections ");
            var periods=new List<int>();
            var amps=new List<int>();
            var sections=(JArray)source["sections"];
            Check(sections.Count>=1 && sections.Count<=3);
            foreach (JObject s in sections) Section(s,periods,amps);
            int count=(amps.Count+Number(source["rest"],0,300000)/25+3)/4;
            Check(count<=3000 && count==frames.Count);
            for (int i=0; i<count; i++)
            {
                Check(frames[i].Type==JTokenType.String);
                string frame=(string)frames[i];
                Check(frame.Length==16);
                for (int j=0; j<4; j++)
                {
                    int k=i*4+j;
                    Check(frame.Substring(j*2,2)==(k<periods.Count ? periods[k] : 10).ToString("X2"));
                    Check(frame.Substring(j*2+8,2)==(k<amps.Count ? amps[k] : 0).ToString("X2"));
                }
            }
        }

        internal static void Validate(JObject lib, JObject defaults, HashSet<string> eventKeys)
        {
            Fields(lib," version revision items sources bindings ");
            Number(lib["version"],1,1);
            Check(lib["revision"].Type==JTokenType.String && ((string)lib["revision"]).Length<=64);
            JObject items=(JObject)lib["items"];
            Check(items.Count<=128);
            var sources = (JObject)lib["sources"] ?? new JObject();
            foreach (var pair in sources.Properties())
                Check(items[pair.Name]!=null && pair.Value.Type==JTokenType.Object);
            foreach (var entry in items.Properties())
            {
                Check(defaults[entry.Name]!=null || Regex.IsMatch(entry.Name,@"\Auser-[a-f0-9-]{1,48}\z"));
                Verify((JObject)entry.Value,(JObject)sources[entry.Name]);
            }
            foreach (var b in ((JObject)lib["bindings"]).Properties())
            {
                string key = b.Name;
                if (key.EndsWith(".A", StringComparison.Ordinal) || key.EndsWith(".B", StringComparison.Ordinal))
                    key = key.Substring(0, key.Length-2);
                Check(eventKeys.Contains(key));
                Check(b.Value.Type==JTokenType.String &&
                    (defaults[(string)b.Value]!=null || items[(string)b.Value]!=null));
            }
        }

        internal static string[] Scale(JArray frames, int percent)
        {
            Check(percent>=0 && percent<=100);
            var result=new string[frames.Count];
            for (int i=0;i<frames.Count;i++)
            {
                string frame=(string)frames[i];
                string value=frame.Substring(0,8);
                for (int j=8;j<16;j+=2)
                    value+=(int.Parse(frame.Substring(j,2),NumberStyles.HexNumber)*percent/100).ToString("X2");
                result[i]=value;
            }
            return result;
        }
    }
}
