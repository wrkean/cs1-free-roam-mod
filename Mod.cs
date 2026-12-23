using System;
using CitiesHarmony.API;
using ColossalFramework;
using ICities;
using UnityEngine;

namespace FreeRoam
{
    public class Mod : LoadingExtensionBase, IUserMod
    {
        private static GameObject controllerObject;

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
            HarmonyHelper.DoOnHarmonyReady(Patches.Apply);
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
