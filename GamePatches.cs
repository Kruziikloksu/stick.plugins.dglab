using System;
using HarmonyLib;
using UnityEngine;

namespace StickPluginsDgLab
{
    internal static class GameEvents
    {
        internal static Plugin Local(Controller controller)
        {
            Plugin plugin = Plugin.Instance;
            return plugin != null && plugin.Enabled && controller != null &&
                EventRules.Owns(controller.HasControl, controller.isAI, controller.playerID, plugin.SelectedPlayer)
                ? plugin : null;
        }

        internal static Plugin Local(Component component)
        {
            return component != null && Plugin.Instance != null && Plugin.Instance.Enabled
                ? Local(component.GetComponent<Controller>()) : null;
        }

        internal static void Damage(HealthHandler handler, float before, DamageType type)
        {
            var plugin = Local(handler);
            if (plugin == null) return;
            var info = handler.GetComponent<CharacterInformation>();
            float lost = EventRules.Damage(before, handler.health, info == null || info.isDead);
            if (lost > 0) plugin.EmitDamage(lost, type);
        }
    }

    [HarmonyPatch(typeof(HealthHandler), "TakeDamage", new Type[] { typeof(float), typeof(Controller), typeof(DamageType), typeof(bool), typeof(Vector3), typeof(Vector3) })]
    internal static class DamagePatch
    {
        private static void Prefix(HealthHandler __instance, out float __state) { __state = __instance.health; }
        private static void Postfix(HealthHandler __instance, float __state, DamageType dmgType, bool __result)
        {
            if (__result) GameEvents.Damage(__instance, __state, dmgType);
        }
    }

    [HarmonyPatch(typeof(HealthHandler), "TakeDamage", new Type[] { typeof(float), typeof(byte), typeof(bool) })]
    internal static class NetworkDamagePatch
    {
        private static void Prefix(HealthHandler __instance, out float __state) { __state = __instance.health; }
        private static void Postfix(HealthHandler __instance, float __state)
        {
            GameEvents.Damage(__instance, __state, DamageType.Other);
        }
    }

    // ForcedDie also runs during network character replacement. Only Die is a gameplay death.
    [HarmonyPatch(typeof(HealthHandler), "Die")]
    internal static class DeathPatch
    {
        private static void Prefix(HealthHandler __instance, out CharacterInformation __state)
        {
            var info = GameEvents.Local(__instance) != null ? __instance.GetComponent<CharacterInformation>() : null;
            __state = info != null && !info.isDead ? info : null;
        }
        private static void Postfix(HealthHandler __instance, CharacterInformation __state)
        {
            if (__state != null && __state.isDead) GameEvents.Local(__instance)?.EmitDeath();
        }
    }

    [HarmonyPatch(typeof(Controller), "Jump", new Type[] { typeof(bool), typeof(bool) })]
    internal static class JumpPatch
    {
        private static void Prefix(Controller __instance, out float __state)
        {
            var info = GameEvents.Local(__instance) != null ? __instance.GetComponent<CharacterInformation>() : null;
            __state = info == null ? -1f : info.sinceJumped;
        }

        private static void Postfix(Controller __instance, float __state)
        {
            if (__state <= 0) return;
            var info = __instance.GetComponent<CharacterInformation>();
            if (info != null && EventRules.Jump(__state, info.sinceJumped)) GameEvents.Local(__instance)?.EmitJump();
        }
    }

    [HarmonyPatch(typeof(Fighting), "ThrowWeapon")]
    internal static class ThrowPatch
    {
        private static void Prefix(Fighting __instance, out bool __state) { __state = __instance.weapon != null; }
        private static void Postfix(Fighting __instance, bool justDrop, bool __state)
        {
            if (EventRules.Throw(justDrop, MatchmakingHandler.IsNetworkMatch, false, __state, __instance.weapon != null))
                GameEvents.Local(__instance)?.EmitThrow();
        }
    }

    [HarmonyPatch(typeof(Fighting), "NetworkThrowWeapon")]
    internal static class NetworkThrowPatch
    {
        private static void Postfix(Fighting __instance, bool justDrop)
        {
            if (EventRules.Throw(justDrop, true, true, false, false)) GameEvents.Local(__instance)?.EmitThrow();
        }
    }

    [HarmonyPatch(typeof(Fighting), "Attack")]
    internal static class MeleePatch
    {
        private struct Attempt
        {
            internal float Counter;
            internal Weapon Weapon;
        }

        private static void Prefix(Fighting __instance, out Attempt __state)
        {
            __state = new Attempt { Counter = __instance.counter, Weapon = __instance.weapon };
        }

        private static void Postfix(Fighting __instance, Attempt __state)
        {
            var weapon = __state.Weapon;
            if (!EventRules.Melee(weapon != null && weapon.isGun, __state.Counter, __instance.counter)) return;
            float weight = weapon == null ? 0.45f :
                Mathf.Clamp01((weapon.screenShakeAmount + weapon.recoil * 0.2f + weapon.swingForceMultiplier * 2f) / 12f);
            GameEvents.Local(__instance)?.EmitAttack(false, weight);
        }
    }

    // Also covers delayed shots and bursts fired outside Fighting.Attack().
    [HarmonyPatch(typeof(Weapon), "ActuallyShoot")]
    internal static class ShotPatch
    {
        private static void Postfix(Weapon __instance, bool networkForce, Fighting ___fighting)
        {
            if (networkForce || !__instance.isGun) return;
            float weight = Mathf.Clamp01((__instance.recoil * 0.9f + __instance.torsoRecoil * 0.45f +
                __instance.screenShakeAmount * 1.15f) / 24f);
            GameEvents.Local(___fighting)?.EmitAttack(true, weight);
        }
    }

    [HarmonyPatch(typeof(Fighting), "PickUpWeapon")]
    internal static class PickupPatch
    {
        private static void Prefix(GameObject go, GameObject ___lastPickedUpWeapon, out bool __state)
        {
            // Null source is used for network inventory sync and automatic weapon changes.
            __state = go != null && (go != ___lastPickedUpWeapon ||
                (go.GetComponent<WeaponPickUp>() != null && go.GetComponent<WeaponPickUp>().unEnding));
        }

        private static void Postfix(Fighting __instance, bool __state)
        {
            if (__state && __instance.weapon != null) GameEvents.Local(__instance)?.EmitPickup();
        }
    }

    [HarmonyPatch(typeof(Controller), "OnKilledEnemy")]
    internal static class KillPatch
    {
        private static void Postfix(Controller __instance, Controller enemyKilled)
        {
            if (enemyKilled != null && enemyKilled != __instance) GameEvents.Local(__instance)?.EmitKill();
        }
    }

    [HarmonyPatch(typeof(PunchForce), "OnCollisionEnter")]
    internal static class PunchBlockPatch
    {
        private static void Prefix(Fighting ___fighting, out float __state)
        {
            __state = ___fighting != null ? ___fighting.counter : -1f;
        }

        private static void Postfix(Fighting ___fighting, float __state)
        {
            // Successful parry is the only branch in OnCollisionEnter that sets a negative counter.
            if (__state >= 0 && ___fighting != null && ___fighting.counter < 0)
                GameEvents.Local(___fighting)?.EmitBlocked(___fighting.weapon == null);
        }
    }

    [HarmonyPatch(typeof(ProjectileCollision), "HitObject")]
    internal static class ProjectileBlockPatch
    {
        private static void Postfix(ProjectileCollision __instance, bool __result, Controller ___ricochetCauser)
        {
            if (__result && ___ricochetCauser != __instance.damager)
                GameEvents.Local(__instance.damager)?.EmitBlocked(false);
        }
    }

    [HarmonyPatch(typeof(ThrownWeapon), "Stick")]
    internal static class ThrownBlockPatch
    {
        private static void Prefix(ThrownWeapon __instance, RaycastHit hit, out Fighting __state)
        {
            __state = null;
            if (Plugin.Instance == null || !Plugin.Instance.Enabled || hit.rigidbody == null ||
                hit.rigidbody.GetComponent<BodyPart>() == null) return;
            var root = hit.rigidbody.transform.root;
            var block = root.GetComponent<BlockHandler>();
            var rig = __instance.GetComponent<Rigidbody>();
            if (block != null && block.isBlocking && rig != null && root.GetComponent<Controller>() != __instance.damager &&
                Vector3.Angle(-block.blockAngle, rig.velocity) < block.blockForce * 40f)
                __state = root.GetComponent<Fighting>();
        }

        private static void Postfix(ThrownWeapon __instance, Fighting __state)
        {
            if (__state == null || __state.weapon == null) return;
            GameEvents.Local(__instance.damager)?.EmitBlocked(false);
            GameEvents.Local(__state)?.EmitPickup();
        }
    }
}
