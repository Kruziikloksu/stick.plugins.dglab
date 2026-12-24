using System;
using System.Collections.Generic;

namespace StickPluginsDgLab
{
    // One immutable library revision for the picker, the draw and both output channels.
    internal sealed class DeathWave
    {
        internal readonly string Id, Chinese, English;
        internal readonly int Length;
        internal readonly Func<int, string[]> Scale;

        internal DeathWave(string id, string chinese, string english, int length, Func<int, string[]> scale)
        {
            Id = id;
            Chinese = chinese;
            English = english;
            Length = length;
            Scale = scale;
        }
    }

    internal sealed class DeathPool
    {
        internal const int MaxDraws = 16;
        internal const string Default = "official";
        internal readonly List<DeathWave>[] Groups = {
            new List<DeathWave>(), new List<DeathWave>(), new List<DeathWave>()
        };
        internal readonly DeathWave FixedA, FixedB;
        private readonly List<DeathWave> selected = new List<DeathWave>();
        internal int Count { get { return selected.Count; } }

        internal DeathPool(IEnumerable<DeathWave> catalog, string selection, DeathWave fixedA, DeathWave fixedB)
        {
            FixedA = fixedA;
            FixedB = fixedB;
            var ids = new HashSet<string>(selection.Split(','));
            foreach (var wave in catalog)
            {
                int group = wave.Id.StartsWith("user-", StringComparison.Ordinal) ? 1 :
                    wave.Id.StartsWith("game-", StringComparison.Ordinal) ? 2 : 0;
                Groups[group].Add(wave);
                if (selection == Default ? group == 0 : ids.Contains(wave.Id)) selected.Add(wave);
            }
            Groups[1].Reverse();
        }

        internal bool Contains(DeathWave wave) { return selected.Contains(wave); }

        // Store IDs, never labels or positions. Keep selections from the other tabs.
        internal string Change(int group, DeathWave single, bool include)
        {
            var ids = new List<string>();
            for (int i = 0; i < Groups.Length; i++)
                foreach (var wave in Groups[i])
                {
                    bool changing = group == i && (single == null || single == wave);
                    if (changing ? include : Contains(wave)) ids.Add(wave.Id);
                }
            return string.Join(",", ids.ToArray());
        }

        internal List<DeathWave> Draw(Random random, int count)
        {
            var draw = new List<DeathWave>();
            if (Count == 0) return draw;
            int remaining = 3000;
            for (int i = 0; i < Math.Min(count, MaxDraws); i++)
            {
                var next = selected[random.Next(Count)];
                if (next.Length > remaining) break;
                remaining -= next.Length;
                draw.Add(next);
            }
            return draw;
        }

        internal string[] Render(List<DeathWave> draw, bool channelA, int strength)
        {
            if (strength == 0) return null;
            var fixedWave = channelA ? FixedA : FixedB;
            if (fixedWave != null) return fixedWave.Scale(strength);
            if (draw.Count == 0) return null;
            var frames = new List<string>();
            foreach (var wave in draw) frames.AddRange(wave.Scale(strength));
            return frames.ToArray();
        }
    }
}
