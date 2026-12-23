using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Harmony patches so the game's keyboard shortcuts (pause on Space, info views on Tab,
    /// Escape/pause menu, tool switches) do not interfere while Free Roam is active.
    /// </summary>
    public static class Patches
    {
        public const string HarmonyId = "com.freeroam.mod";
        private static Harmony harmony;
        private static bool applied;

        public static void Apply()
        {
            if (applied) return;
            try
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                applied = true;
                Debug.Log("[FreeRoam] Harmony patches applied.");
            }
            catch (System.Exception e)
            {
                Debug.LogError("[FreeRoam] Failed to apply Harmony patches: " + e);
            }
        }

        public static void Remove()
        {
            if (!applied || harmony == null) return;
            try
            {
                harmony.UnpatchAll(HarmonyId);
                Debug.Log("[FreeRoam] Harmony patches removed.");
            }
            catch (System.Exception e)
            {
                Debug.LogError("[FreeRoam] Failed to remove Harmony patches: " + e);
            }
            applied = false;
            harmony = null;
        }

        [HarmonyPatch(typeof(GameKeyShortcuts), "OnProcessKeyEvent")]
        private static class KeyEventPatch
        {
            private static bool Prefix(EventType eventType, KeyCode keyCode, EventModifiers modifiers)
            {
                // Swallow all game keyboard shortcuts while in free roam.
                return !FreeRoamController.IsActive;
            }
        }

        [HarmonyPatch(typeof(GameKeyShortcuts), "Escape")]
        private static class EscapePatch
        {
            private static bool Prefix()
            {
                if (!FreeRoamController.IsActive) return true;
                if (FreeRoamController.Instance != null) FreeRoamController.Instance.ExitNow();
                return false;
            }
        }

        [HarmonyPatch(typeof(GameKeyShortcuts), "SteamEscape")]
        private static class SteamEscapePatch
        {
            private static bool Prefix()
            {
                if (!FreeRoamController.IsActive) return true;
                if (FreeRoamController.Instance != null) FreeRoamController.Instance.ExitNow();
                return false;
            }
        }

        [HarmonyPatch(typeof(CameraTool), "OnEnable")]
        private static class CameraToolPatch
        {
            private static bool Prefix()
            {
                return !FreeRoamController.IsActive;
            }
        }
    }
}
