using System;
using CitiesHarmony.API;
using ColossalFramework;
using ICities;
using UnityEngine;

namespace FreeRoam
{
    public class Mod : LoadingExtensionBase, IUserMod
    {
        internal const string SettingsFileName = "FreeRoamSettings";
        private static SettingsFile settingsFile;
        private static SavedBool returnToExitPosition;
        private static SavedFloat engineVolume;
        private static SavedFloat mapRefreshRate;

        private static GameObject controllerObject;

        /// <summary>Keep the game camera at the exit location instead of the entry location.</summary>
        public static bool ReturnToExitPosition
        {
            get { return returnToExitPosition == null || returnToExitPosition.value; }
        }

        /// <summary>How often the radial minimap redraws, in Hz.</summary>
        public static float MapRefreshRate
        {
            get { return mapRefreshRate == null ? 5f : Mathf.Clamp(mapRefreshRate.value, 1f, 60f); }
        }

        /// <summary>Engine volume multiplier (0..1) for the driven vehicle.</summary>
        public static float EngineVolume
        {
            get { return engineVolume == null ? 0.7f : Mathf.Clamp01(engineVolume.value); }
        }

        public string Name
        {
            get { return "Free Roam"; }
        }

        public string Description
        {
            get { return "Walk and drive freely around your city with direct player control. F5 toggles Free Roam."; }
        }

        public void OnEnabled()
        {
            EnsureSettings();
            HarmonyHelper.DoOnHarmonyReady(Patches.Apply);
        }

        private static void EnsureSettings()
        {
            if (returnToExitPosition != null) return;
            try
            {
                settingsFile = new SettingsFile();
                settingsFile.fileName = SettingsFileName;
                GameSettings.AddSettingsFile(settingsFile);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[FreeRoam] Could not load settings file: " + e.Message);
            }
            returnToExitPosition = new SavedBool("returnCameraToExit", SettingsFileName, true, true);
            engineVolume = new SavedFloat("engineVolume", SettingsFileName, 0.7f, true);
            mapRefreshRate = new SavedFloat("mapRefreshRate", SettingsFileName, 5f, true);
        }

        public void OnSettingsUI(UIHelperBase helper)
        {
            EnsureSettings();
            UIHelperBase group = helper.AddGroup("Free Roam");
            group.AddCheckbox("Return the camera to where Free Roam was exited", ReturnToExitPosition, OnReturnToExitChanged);
            group.AddSlider("Engine volume", 0f, 1f, 0.05f, EngineVolume, OnEngineVolumeChanged);
            group.AddSlider("Minimap refresh rate (Hz)", 1f, 60f, 1f, MapRefreshRate, OnMapRefreshRateChanged);
            helper.AddGroup("Warning: refresh rates above ~30 Hz rebuild the minimap texture very often and can reduce FPS.");
            group.AddSpace(8);
            group.AddButton("Open the controls list", delegate { Debug.Log("[FreeRoam] F5 start, Tab drive/walk, E enter car, V view, H HUD, R reset, Esc exit."); });
        }

        private void OnEngineVolumeChanged(float value)
        {
            if (engineVolume != null) engineVolume.value = Mathf.Clamp01(value);
            try { GameSettings.SaveAll(); }
            catch (Exception e) { Debug.LogWarning("[FreeRoam] Could not save settings: " + e.Message); }
        }

        private void OnMapRefreshRateChanged(float value)
        {
            if (mapRefreshRate != null) mapRefreshRate.value = Mathf.Clamp(value, 1f, 60f);
            try { GameSettings.SaveAll(); }
            catch (Exception e) { Debug.LogWarning("[FreeRoam] Could not save settings: " + e.Message); }
        }

        private void OnReturnToExitChanged(bool value)
        {
            if (returnToExitPosition != null) returnToExitPosition.value = value;
            try { GameSettings.SaveAll(); }
            catch (Exception e) { Debug.LogWarning("[FreeRoam] Could not save settings: " + e.Message); }
        }

        public void OnDisabled()
        {
            if (HarmonyHelper.IsHarmonyInstalled)
            {
                Patches.Remove();
            }
            DestroyController();
        }

        public override void OnCreated(ILoading loading)
        {
            base.OnCreated(loading);
        }

        public override void OnLevelLoaded(LoadMode mode)
        {
            base.OnLevelLoaded(mode);
            if (!ToolsModifierControl.isGame)
            {
                return;
            }
            try
            {
                DestroyController();
                controllerObject = new GameObject("FreeRoamController");
                UnityEngine.Object.DontDestroyOnLoad(controllerObject);
                controllerObject.AddComponent<FreeRoamController>();
                Debug.Log("[FreeRoam] Controller created (mode=" + mode + "). Press F5 in-game to toggle Free Roam.");
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Failed to create controller: " + e);
            }
        }

        public override void OnLevelUnloading()
        {
            DestroyController();
            base.OnLevelUnloading();
        }

        public override void OnReleased()
        {
            DestroyController();
            base.OnReleased();
        }

        private static void DestroyController()
        {
            if (controllerObject != null)
            {
                try
                {
                    FreeRoamController c = controllerObject.GetComponent<FreeRoamController>();
                    if (c != null && FreeRoamController.IsActive)
                    {
                        c.ExitNow();
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[FreeRoam] Cleanup warning: " + e.Message);
                }
                UnityEngine.Object.Destroy(controllerObject);
                controllerObject = null;
            }
        }
    }
}
