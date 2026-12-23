using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace StickPluginsDgLab
{
    public sealed partial class Plugin
    {
        private enum Trigger { Damage, Death, Melee, Shoot, Jump, Blocked, Parried, Throw, Pickup, Kill }

        private sealed class Effect
        {
            internal readonly Trigger Trigger;
            internal readonly string Label;
            internal readonly ConfigEntry<float> Level, LevelB;
            internal readonly ConfigEntry<bool> EnableA, EnableB;
            internal bool Active(ArmedChannels state)
            {
                return (state.Allows(1) && EnableA.Value && Level.Value>0) ||
                       (state.Allows(2) && EnableB.Value && LevelB.Value>0);
            }
            internal int Count;
            internal Effect(Trigger type, string label, ConfigEntry<float> level,
                ConfigEntry<float> levelB, ConfigEntry<bool> enabledA, ConfigEntry<bool> enabledB)
            {
                Trigger = type;
                Label = label;
                Level = level;
                LevelB = levelB;
                EnableA = enabledA;
                EnableB = enabledB;
            }
        }

        private readonly Dictionary<Trigger, Effect> effects = new Dictionary<Trigger, Effect>();
        private readonly List<Effect> orderedEffects = new List<Effect>();
        private readonly System.Random random = new System.Random();
        private IWaveLibrary waves;
        private float nextWaveCheck;
        private float nextShot;
        private string latestEvent = "No events yet";

        private void BindEvents()
        {
            Bind(Trigger.Damage, "Damage", "DamageCoeff", 1f);
            Bind(Trigger.Death, "Death", "DeathCoeff", 1f);
            Bind(Trigger.Melee, "Melee", "MeleeAttackCoeff", 0.09580839f);
            Bind(Trigger.Shoot, "Shot", "ShootCoeff", 0.1017964f);
            Bind(Trigger.Jump, "Jump", "JumpCoeff", 0.1526946f);
            Bind(Trigger.Blocked, "Shot blocked", "BlockedCoeff", 0.1467066f);
            Bind(Trigger.Parried, "Punch parried", "PunchBlockedCoeff", 1f);
            Bind(Trigger.Throw, "Throw", "ThrowCoeff", 0.1497006f);
            Bind(Trigger.Pickup, "Pickup", "PickupCoeff", 0.1017964f);
            Bind(Trigger.Kill, "Kill", "KillCoeff", 0.1976048f);
        }

        private void Bind(Trigger type, string label, string key, float initial)
        {
            var level = Config.Bind("Events", key, initial,
                new ConfigDescription(label + " intensity. Zero disables the event.", new AcceptableValueRange<float>(0f, 1f)));
            // Existing installs keep their original A value and initialize B to that value once.
            var levelB = Config.Bind("Events", key+"B", level.Value,
                new ConfigDescription(label + " B intensity.", new AcceptableValueRange<float>(0f,1f)));
            var effect = new Effect(type, label, level, levelB,
                Config.Bind("Channels", type+"A", true, label+" on A"),
                Config.Bind("Channels", type+"B", true, label+" on B"));
            effects.Add(type, effect);
            orderedEffects.Add(effect);
        }

        internal void EmitDamage(float damage, DamageType type)
        {
            Play(Trigger.Damage, damage, type == DamageType.LocalDamage);
        }
        internal void EmitDeath() { Play(Trigger.Death); }
        internal void EmitJump() { Play(Trigger.Jump); }
        internal void EmitBlocked(bool heavy) { Play(heavy ? Trigger.Parried : Trigger.Blocked); }
        internal void EmitThrow() { Play(Trigger.Throw); }
        internal void EmitPickup() { Play(Trigger.Pickup); }
        internal void EmitKill() { Play(Trigger.Kill); }
        internal void EmitAttack(bool gun, float weight) { Play(gun ? Trigger.Shoot : Trigger.Melee, weight); }

        private void Play(Trigger kind, float input = 0.5f, bool localDamage = false, bool test = false)
        {
            if (!Enabled) return;
            var effect = effects[kind];
            float raw = 100;
            switch (kind)
            {
                case Trigger.Damage: raw = Mathf.Lerp(55, 100, Mathf.Clamp01(input / 55)); break;
                case Trigger.Shoot: raw = 80 + 20 * input; break;
                case Trigger.Melee: raw = 85 + 15 * input; break;
                case Trigger.Jump: raw = 90; break;
                case Trigger.Blocked: raw = 85; break;
                case Trigger.Pickup: raw = 80; break;
                case Trigger.Throw:
                case Trigger.Kill: raw = 95; break;
            }
            int a = EventRules.ChannelScale(raw, effect.Level.Value, intensityScaleConfig.Value,
                effect.EnableA.Value, channels.Allows(1));
            int b = EventRules.ChannelScale(raw, effect.LevelB.Value, intensityScaleConfig.Value,
                effect.EnableB.Value, channels.Allows(2));
            if (a == 0 && b == 0) return;
            if (!test && kind == Trigger.Shoot)
            {
                if (Time.unscaledTime < nextShot) return;
                nextShot = Time.unscaledTime + 0.1f;
            }
            // Keep random presets in sync unless the user bound different waves to A and B.
            int[] pair = null;
            if (kind==Trigger.Death && randomDeathPresetConfig.Value)
            {
                int count = info.Single || info.DeviceType=="OVC_1" ? 20 : waves.PresetCount;
                pair=new[]{random.Next(count),random.Next(count)};
            }
            var framesA=Frames(kind,input,localDamage,a,".A",pair);
            var framesB=Frames(kind,input,localDamage,b,".B",pair);
            if (!test) effect.Count++;
            latestEvent = (test ? "Test / " : "") + effect.Label + "    A " + Describe(framesA,a) + "    B " + Describe(framesB,b);
            QueuePulse(framesA,framesB,kind == Trigger.Death || kind == Trigger.Parried || clearBeforePulseConfig.Value);
        }

        private static string Describe(string[] frames,int scale)
        {
            return frames==null ? "-" : scale+"% "+frames.Length*100+" ms";
        }

        private string[] Frames(Trigger kind,float input,bool localDamage,int s,string channel,int[] pair)
        {
            if (s==0) return null;
            string original = "game-" + kind;
            if (kind == Trigger.Damage)
                original += input >= 45 || localDamage ? "45" : input >= 20 ? "20" : "";
            var frames = waves.Resolve(kind+channel, original, s);
            if (frames == null) switch (kind)
            {
                case Trigger.Damage:
                    frames = input >= 45 || localDamage ? WaveBurst(s, 112, 2) :
                        input >= 20 ? WaveBurst(s, 92, 2) : WaveBurst(s, 68, 1);
                    break;
                case Trigger.Death: frames = pair!=null ? RandomPresetPair(s,pair) : WaveDeath(s); break;
                case Trigger.Shoot: frames = WaveShot(s); break;
                case Trigger.Melee: frames = WaveSwing(s); break;
                case Trigger.Jump: frames = WaveRise(s); break;
                case Trigger.Parried: frames = WaveBlockedHeavy(s); break;
                case Trigger.Blocked: frames = WaveBlockedLight(s); break;
                case Trigger.Throw: frames = WaveSweep(s); break;
                case Trigger.Pickup: frames = WaveDoubleTap(s); break;
                case Trigger.Kill: frames = WaveReward(s); break;
                default: return null;
            }
            return frames;
        }

        private string[] RandomPresetPair(int strength,int[] pair)
        {
            string prefix = info.Single ? "panther-" : info.DeviceType=="OVC_1" ? "ovc-" : "preset-";
            var frames = new List<string>();
            foreach(int index in pair)
            {
                var next = waves.Preset(prefix,index,strength);
                if (frames.Count + next.Length > 3000) break;
                frames.AddRange(next);
            }
            return frames.ToArray();
        }
    }
}
