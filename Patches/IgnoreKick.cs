using HarmonyLib;
using UnityEngine;

[HarmonyPatch(typeof(MultiplayerManager), "OnKicked")]
class IgnoreKick
{
    public static bool Prefix(ref byte[] data)
    {
        MultiplayerManager.KickResponse kickResponse = (MultiplayerManager.KickResponse)data[0];
        Debug.LogWarning("Received Kick Message, the reason is: " + kickResponse.ToString());
        return false;
    }
}