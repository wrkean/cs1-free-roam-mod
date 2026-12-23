using System;
using ColossalFramework;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Visual representation of the player character. Uses a real game CitizenInfo prefab
    /// (skinned mesh + animator) when available, with a primitive mannequin as fallback.
    /// </summary>
    public class CharacterRig
    {
        private MonoBehaviour owner;
        private GameObject root;
        private CitizenInfo template;
        private CitizenInfo instance;
        private Animator animator;
        private SkinnedMeshRenderer skinRenderer;
        private Color primaryColor = Color.white;

        private bool usingFallback;
        private Transform fallbackBody;
        private Transform fallbackHead;
        private Transform fallbackArmL;
        private Transform fallbackArmR;
        private Transform fallbackLegL;
        private Transform fallbackLegR;
        private float fallbackPhase;

        private int currentStateHash;

        public float Height { get; private set; }
        public float Radius { get; private set; }
        public bool IsValid { get { return root != null; } }
        public string SourceName { get; private set; }

        public CharacterRig(MonoBehaviour owner)
        {
            this.owner = owner;
            Height = 1.8f;
            Radius = 0.4f;
        }

        public bool Create()
        {
            if (root != null) return true;
            try
            {
                template = FindTemplate();
                if (template != null)
                {
                    if (CreateFromPrefab(template))
                    {
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Citizen prefab setup failed: " + e);
            }
            // Clean up any partially created prefab instance.
            DestroyPrefabInstance();
            return CreateFallback();
        }

        private CitizenInfo FindTemplate()
        {
            CitizenInfo best = null;
            float bestScore = float.MaxValue;
            uint count = (uint)PrefabCollection<CitizenInfo>.PrefabCount();
            int logged = 0;
            for (uint i = 0; i < count; i++)
            {
                CitizenInfo ci = null;
                try { ci = PrefabCollection<CitizenInfo>.GetPrefab(i); } catch { }
                if (ci == null || !ci.m_prefabInitialized || ci.m_skinRenderer == null) continue;
                string n = ci.gameObject.name;
                string lower = n.ToLowerInvariant();
                // Farm animals / pets also use CitizenInfo; never pick them for the player.
                if (ci.m_class != null && ci.m_class.m_service == ItemClass.Service.Industrial) continue;
                if (lower.Contains("pig") || lower.Contains("cow") || lower.Contains("chicken") || lower.Contains("seagull") || lower.Contains("dog") || lower.Contains("cat") || lower.Contains("bird") || lower.Contains("animal")) continue;
                bool rootAnim = ci.GetComponent<Animator>() != null;
                bool childAnim = ci.GetComponentInChildren<Animator>() != null;
                if (logged < 24)
                {
                    Debug.Log("[FreeRoam] Citizen prefab candidate: " + n + " age=" + ci.m_agePhase + " gender=" + ci.m_gender + " service=" + (ci.m_class != null ? ci.m_class.m_service.ToString() : "null") + " animator=" + rootAnim + "/" + childAnim);
                    logged++;
                }
                float score = 0f;
                if (ci.m_agePhase >= Citizen.AgePhase.Adult0 && ci.m_agePhase <= Citizen.AgePhase.Adult3)
                {
                    score += (int)ci.m_agePhase - (int)Citizen.AgePhase.Adult0;
                }
                else if (ci.m_agePhase == Citizen.AgePhase.Young0 || ci.m_agePhase == Citizen.AgePhase.Young1 || ci.m_agePhase == Citizen.AgePhase.Young2)
                {
                    score += 12f;
                }
                else
                {
                    score += 100f + (int)ci.m_agePhase;
                }
                // Prefer ordinary residential citizens; service workers are fine as a fallback.
                if (ci.m_class != null && ci.m_class.m_service == ItemClass.Service.Residential)
                {
                    score -= 4f;
                }
                if (lower.Contains("educated")) score -= 2f;
                if (lower.Contains("bluecollar")) score += 0f;
                if (ci.m_gender == Citizen.Gender.Female) score += 0.5f;
                if (rootAnim || childAnim) score -= 5f;
                if (ci.m_animator == null) score += 20f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = ci;
                }
            }
            if (best != null)
            {
                Debug.Log("[FreeRoam] Selected citizen prefab: " + best.gameObject.name + " age=" + best.m_agePhase + " score=" + bestScore);
            }
            else
            {
                Debug.LogWarning("[FreeRoam] No usable CitizenInfo prefab found; using mannequin fallback.");
            }
            return best;
        }

        private static bool anaHasAnimator(CitizenInfo ci)
        {
            return ci != null && (ci.m_animator != null || ci.GetComponent<Animator>() != null);
        }

        private bool CreateFromPrefab(CitizenInfo prefab)
        {
            GameObject go = UnityEngine.Object.Instantiate(prefab.gameObject) as GameObject;
            if (go == null) return false;
            go.name = "FreeRoamCharacter";
            go.transform.SetParent(owner.transform, false);
            go.SetActive(true);

            instance = go.GetComponent<CitizenInfo>();
            if (instance == null)
            {
                UnityEngine.Object.Destroy(go);
                instance = null;
                return false;
            }
            instance.m_instancePool = null;
            instance.InitializePrefabInstance(prefab);

            animator = go.GetComponent<Animator>();
            if (animator == null) animator = go.GetComponentInChildren<Animator>();
            if (animator == null) animator = instance.m_animator;
            skinRenderer = instance.m_skinRenderer;
            if (skinRenderer == null) skinRenderer = go.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skinRenderer == null || animator == null)
            {
                Debug.LogWarning("[FreeRoam] Citizen instance missing renderer/animator; falling back.");
                DestroyPrefabInstance();
                return false;
            }

            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            skinRenderer.updateWhenOffscreen = true;
            skinRenderer.enabled = true;

            Height = Mathf.Clamp(prefab.m_height, 1.2f, 3.5f);
            Radius = Mathf.Clamp(prefab.m_radius, 0.25f, 0.8f);
            primaryColor = prefab.m_color0;
            if (primaryColor.a <= 0.01f) primaryColor = Color.white;

            // Apply the same colors the simulation would use for a CitizenAI instance.
            try
            {
                instance.SetExtraRenderParameters(prefab.m_color1, prefab.m_color2, prefab.m_color3);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[FreeRoam] SetExtraRenderParameters failed: " + e.Message);
            }

            root = go;
            SourceName = prefab.gameObject.name;
            usingFallback = false;
            currentStateHash = 0;
            Debug.Log("[FreeRoam] Walking character ready: " + SourceName + " height=" + Height + " radius=" + Radius);
            return true;
        }

        private bool CreateFallback()
        {
            usingFallback = true;
            Height = 1.8f;
            Radius = 0.35f;
            primaryColor = Color.white;
            root = new GameObject("FreeRoamCharacterFallback");
            root.transform.SetParent(owner.transform, false);

            Material shirt = VisualUtil.CreateMaterial(new Color(0.15f, 0.45f, 0.85f), null);
            Material trousers = VisualUtil.CreateMaterial(new Color(0.18f, 0.2f, 0.25f), null);
            Material skin = VisualUtil.CreateMaterial(new Color(0.86f, 0.67f, 0.52f), shirt);

            fallbackBody = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "Body", new Vector3(0f, 1.12f, 0f), new Vector3(0.46f, 0.62f, 0.26f), Quaternion.identity, shirt).transform;
            fallbackHead = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Sphere, "Head", new Vector3(0f, 1.66f, 0f), new Vector3(0.34f, 0.36f, 0.34f), Quaternion.identity, skin).transform;
            fallbackArmL = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "ArmL", new Vector3(-0.32f, 1.10f, 0f), new Vector3(0.13f, 0.58f, 0.16f), Quaternion.identity, shirt).transform;
            fallbackArmR = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "ArmR", new Vector3(0.32f, 1.10f, 0f), new Vector3(0.13f, 0.58f, 0.16f), Quaternion.identity, shirt).transform;
            fallbackLegL = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "LegL", new Vector3(-0.13f, 0.42f, 0f), new Vector3(0.17f, 0.78f, 0.19f), Quaternion.identity, trousers).transform;
            fallbackLegR = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "LegR", new Vector3(0.13f, 0.42f, 0f), new Vector3(0.17f, 0.78f, 0.19f), Quaternion.identity, trousers).transform;
            SourceName = "procedural mannequin";
            Debug.Log("[FreeRoam] Walking character ready: procedural mannequin fallback.");
            return true;
        }

        public void SetVisible(bool visible)
        {
            if (root != null && root.activeSelf != visible)
            {
                root.SetActive(visible);
            }
        }

        public void DestroyPrefabInstance()
        {
            if (instance != null)
            {
                try { instance.DestroyPrefabInstance(); } catch { }
                if (instance.gameObject != null) UnityEngine.Object.Destroy(instance.gameObject);
            }
            else if (root != null)
            {
                UnityEngine.Object.Destroy(root);
            }
            instance = null;
            animator = null;
            skinRenderer = null;
            root = null;
        }

        public void Cleanup()
        {
            if (instance != null)
            {
                try { instance.DestroyPrefabInstance(); } catch { }
            }
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            instance = null;
            animator = null;
            skinRenderer = null;
        }

        /// <summary>Updates the character's transform, animation and orientation.</summary>
        public void UpdateCharacter(Vector3 position, Quaternion rotation, Vector3 velocity, bool grounded, float dt)
        {
            if (root == null || !root.activeSelf) return;
            Vector3 planar = new Vector3(velocity.x, 0f, velocity.z);
            float speed = planar.magnitude;

            if (usingFallback)
            {
                UpdateFallback(position, rotation, speed, grounded, dt);
                return;
            }
            if (instance == null || animator == null) return;

            try
            {
                instance.SetRenderParameters(position, rotation, planar, primaryColor, CitizenInfo.AnimationState.Default, false, false);

                CitizenManager cm = Singleton<CitizenManager>.instance;
                int stateHash;
                if (!grounded)
                {
                    stateHash = speed > 4.2f ? cm.ID_sprint : cm.ID_walk_0;
                }
                else if (speed > 4.6f)
                {
                    stateHash = cm.ID_sprint;
                }
                else if (speed > 0.2f)
                {
                    stateHash = cm.ID_walk_0;
                }
                else
                {
                    stateHash = cm.ID_idle;
                }
                if (stateHash != currentStateHash)
                {
                    currentStateHash = stateHash;
                    animator.CrossFade(stateHash, 0.12f, 0, 0f);
                }

                // SetRenderParameters couples animator speed to simulation speed. The city may
                // be paused while we are in free-roam, so keep the character animated regardless.
                float animSpeed;
                if (speed < 0.15f)
                {
                    animSpeed = 0.75f;
                }
                else if (stateHash == cm.ID_sprint)
                {
                    animSpeed = Mathf.Clamp(speed / 5.0f, 0.9f, 2.1f);
                }
                else
                {
                    animSpeed = Mathf.Clamp(speed / 2.2f, 0.8f, 1.7f);
                }
                animator.speed = animSpeed;
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Citizen update error, switching to fallback: " + e);
                // Don't spam every frame; drop the prefab and build the fallback.
                try { instance.DestroyPrefabInstance(); } catch { }
                if (root != null) UnityEngine.Object.Destroy(root);
                root = null;
                instance = null;
                animator = null;
                CreateFallback();
            }
        }

        private void UpdateFallback(Vector3 position, Quaternion rotation, float speed, bool grounded, float dt)
        {
            root.transform.position = position;
            if (speed > 0.1f)
            {
                root.transform.rotation = rotation;
            }
            if (grounded)
            {
                fallbackPhase += dt * Mathf.Lerp(1.5f, 10.5f, Mathf.Clamp01(speed / 6.0f));
            }
            float swing = grounded ? Mathf.Sin(fallbackPhase) * Mathf.Clamp01(speed / 3.0f) * 34f : 12f;
            if (fallbackArmL != null) fallbackArmL.localRotation = Quaternion.Euler(swing, 0f, -5f);
            if (fallbackArmR != null) fallbackArmR.localRotation = Quaternion.Euler(-swing, 0f, 5f);
            if (fallbackLegL != null) fallbackLegL.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            if (fallbackLegR != null) fallbackLegR.localRotation = Quaternion.Euler(swing, 0f, 0f);
            float bob = grounded ? Mathf.Abs(Mathf.Sin(fallbackPhase)) * 0.04f * Mathf.Clamp01(speed / 3f) : 0f;
            if (fallbackBody != null) fallbackBody.localPosition = new Vector3(0f, 1.12f + bob, 0f);
        }
    }
}
