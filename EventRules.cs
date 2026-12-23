using System;

namespace StickPluginsDgLab
{
    // One instance per manual enable. Polling and queued sends may remove channels,
    // but only a new manual enable can restore one, even after the App unmutes it.
    internal sealed class ArmedChannels
    {
        private volatile int mask;
        internal readonly string Binding;
        private readonly string app, device;
        internal ArmedChannels(int playable, string binding, string app, string device)
        {
            mask = playable;
            Binding = binding;
            this.app = app;
            this.device = device;
        }
        internal bool Matches(string binding, string appId, string type)
        {
            return !string.IsNullOrEmpty(binding) && Binding == binding && app == appId && device == type;
        }
        internal int Mask { get { return mask; } }
        internal bool Allows(int channel) { return (mask & channel) != 0; }
        internal void Restrict(int allowed) { lock (this) mask &= allowed; }
    }

    // V4 relays disconnect a sender above 120 messages/s. Leave room for stop,
    // clear, heartbeat and manual commands. Never defer an old game event.
    internal sealed class PulseBudget
    {
        private readonly System.Collections.Generic.Queue<long> sent = new System.Collections.Generic.Queue<long>();
        internal bool Take(long milliseconds, bool replace)
        {
            while (sent.Count > 0 && milliseconds - sent.Peek() >= 1000) sent.Dequeue();
            if (sent.Count >= (replace ? 108 : 100)) return false;
            sent.Enqueue(milliseconds);
            return true;
        }
    }

    // Keep event decisions independent of Unity, including which side of a network echo owns an event.
    internal static class EventRules
    {
        internal static bool Owns(bool hasControl, bool ai, int playerId, int selected)
        {
            return hasControl && !ai && (selected == 0 || playerId + 1 == selected);
        }

        internal static float Damage(float before, float after, bool dead)
        {
            if (dead || after <= 0 || !(after < before) || float.IsInfinity(before)) return 0;
            return before - after;
        }

        internal static bool Melee(bool gun, float previousCounter, float counter)
        {
            return !gun && previousCounter > 0 && counter == 0;
        }

        internal static bool Jump(float before, float after)
        {
            return before > 0 && after == 0;
        }

        internal static bool Throw(bool justDrop, bool online, bool confirmed, bool hadWeapon, bool hasWeapon)
        {
            return !justDrop && (online ? confirmed : !confirmed && hadWeapon && !hasWeapon);
        }

        internal static int ChannelScale(float raw,float level,float master,bool enabled,bool available)
        {
            return enabled && available ? Scale(raw,level,master) : 0;
        }

        internal static int Scale(float raw, float coefficient, float master)
        {
            if (!(coefficient > 0) || !(master > 0) || !(raw > 0)) return 0;
            return Math.Min(100, (int)Math.Round(Math.Min(raw, 100) * Math.Min(coefficient, 1) * Math.Min(master, 1)));
        }
    }
}
