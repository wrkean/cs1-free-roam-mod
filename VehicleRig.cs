using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Visual representation of the player's car. Prefers a real VehicleInfo prefab mesh
    /// rendered with a MaterialPropertyBlock (so wheels/lights animate), with a procedural
    /// primitive car as a fallback.
    /// </summary>
    public class VehicleRig
    {
        public class VehicleOption
        {
            public VehicleInfo info;
            public string displayName;
            public float score;
            public Vector3 size;
        }

        private static List<VehicleOption> catalog;
        private static int catalogPrefabCount = -1;

        private MonoBehaviour owner;
        private GameObject root;
        private GameObject meshObject;
        private MeshRenderer meshRenderer;
        private MaterialPropertyBlock block;

        private Transform fallbackChassis;
        private Transform[] fallbackWheels;
        private GameObject[] fallbackHeadlights;
        private GameObject[] fallbackTaillights;

        private VehicleInfo prefab;
        private VehicleInfo requestedTemplate;
        private bool usingFallback;
        private int idColor;
        private int idTyreMatrix;
        private int idTyrePosition;
        private int idLightState;
        private Color carColor = new Color(0.78f, 0.13f, 0.11f, 0f);

        public float Length { get; private set; }
        public float Width { get; private set; }
        public float Height { get; private set; }
        public bool IsValid { get { return root != null; } }
        public string SourceName { get; private set; }
        public VehicleInfo Prefab { get { return prefab; } }

        public VehicleRig(MonoBehaviour owner, VehicleInfo template = null)
        {
            this.owner = owner;
            requestedTemplate = template;
            Length = 8.8f;
            Width = 3.8f;
            Height = 3.1f;
        }

        public bool Create()
        {
            if (root != null) return true;
            root = new GameObject("FreeRoamVehicle");
            root.transform.SetParent(owner.transform, false);
            root.transform.position = Vector3.zero;

            idColor = Shader.PropertyToID("_Color");
            idTyreMatrix = Shader.PropertyToID("_TyreMatrix");
            idTyrePosition = Shader.PropertyToID("_TyrePosition");
            idLightState = Shader.PropertyToID("_LightState");

            VehicleInfo selected = requestedTemplate != null ? requestedTemplate : FindTemplate();
            if (selected != null && CreateFromPrefab(selected))
            {
                return true;
            }
            if (meshObject != null) UnityEngine.Object.Destroy(meshObject);
            meshObject = null;
            meshRenderer = null;
            return CreateFallback();
        }

        /// <summary>Enumerates usable road vehicles from the game, best ordinary cars first.</summary>
        public static List<VehicleOption> GetCarOptions()
        {
            int count = PrefabCollection<VehicleInfo>.PrefabCount();
            if (catalog != null && catalogPrefabCount == count) return catalog;

            List<VehicleOption> list = new List<VehicleOption>();
            HashSet<string> seen = new HashSet<string>();
            int nNull = 0, nUninit = 0, nNotCar = 0, nNoMesh = 0, nNoMat = 0, nNoGen = 0, nSize = 0, nTrailer = 0;
            for (uint i = 0; i < (uint)count; i++)
            {
                VehicleInfo vi = null;
                try { vi = PrefabCollection<VehicleInfo>.GetPrefab(i); } catch { }
                if (vi == null) { nNull++; continue; }
                if (!vi.m_prefabInitialized) { nUninit++; continue; }
                if ((vi.m_vehicleType & VehicleInfo.VehicleType.Car) == 0) { nNotCar++; continue; }
                if (vi.m_mesh == null) { nNoMesh++; continue; }
                if (vi.m_material == null) { nNoMat++; continue; }
                if (vi.m_generatedInfo == null) { nNoGen++; continue; }

                string name = vi.gameObject.name;
                string n = name.ToLowerInvariant();
                if (n.IndexOf("trailer", StringComparison.Ordinal) >= 0) { nTrailer++; continue; }
                if (seen.Contains(n)) continue;

                Vector3 size = vi.m_generatedInfo.m_size;
                if (size.x < 1.0f || size.z < 2.0f || size.x > 8f || size.z > 24f)
                {
                    Vector3 mb = vi.m_mesh.bounds.size;
                    if (mb.x < 1.0f || mb.z < 2.0f || mb.x > 8f || mb.z > 24f)
                    {
                        nSize++;
                        continue;
                    }
                    size = mb;
                }

                float score = 0f;
                if (n.IndexOf("taxi", StringComparison.Ordinal) >= 0) score += 8f;
                if (n.IndexOf("police", StringComparison.Ordinal) >= 0) score += 12f;
                if (n.IndexOf("van", StringComparison.Ordinal) >= 0) score += 4f;
                if (n.IndexOf("pickup", StringComparison.Ordinal) >= 0) score += 3f;
                if (n.IndexOf("truck", StringComparison.Ordinal) >= 0) score += 10f;
                if (n.IndexOf("bus", StringComparison.Ordinal) >= 0) score += 20f;
                if (n.IndexOf("tractor", StringComparison.Ordinal) >= 0) score += 25f;
                if (n.IndexOf("ambulance", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("fire", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("hearse", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("garbage", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("post", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("maintenance", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("snow", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("vacuum", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("bank", StringComparison.Ordinal) >= 0 ||
                    n.IndexOf("forestry", StringComparison.Ordinal) >= 0)
                {
                    score += 15f;
                }
                if (vi.m_generatedInfo.m_tyres == null || vi.m_generatedInfo.m_tyres.Length < 2) score += 10f;
                // Favour ordinary compact cars (roughly 2.5m wide, 6m long, 1.8m tall).
                score += Mathf.Abs(size.z - 6.2f) * 0.20f + Mathf.Abs(size.x - 2.45f) * 0.40f + Mathf.Abs(size.y - 1.8f) * 0.30f;

                seen.Add(n);
                VehicleOption option = new VehicleOption();
                option.info = vi;
                option.displayName = name;
                option.score = score;
                option.size = size;
                list.Add(option);
            }
            list.Sort(delegate(VehicleOption a, VehicleOption b)
            {
                int cmp = a.score.CompareTo(b.score);
                if (cmp != 0) return cmp;
                return string.Compare(a.displayName, b.displayName, StringComparison.OrdinalIgnoreCase);
            });

            catalog = list;
            catalogPrefabCount = count;
            Debug.Log("[FreeRoam] Vehicle catalog: " + list.Count + " drivable types (prefabs=" + count + " null=" + nNull + " uninit=" + nUninit + " notCar=" + nNotCar + " noMesh=" + nNoMesh + " noMat=" + nNoMat + " noGen=" + nNoGen + " trailer=" + nTrailer + " size=" + nSize + ")");
            for (int i = 0; i < list.Count && i < 6; i++)
            {
                Debug.Log("[FreeRoam] Vehicle option " + i + ": " + list[i].displayName + " score=" + list[i].score + " size=" + list[i].size);
            }
            return list;
        }

        private VehicleInfo FindTemplate()
        {
            List<VehicleOption> options = GetCarOptions();
            VehicleInfo best = options.Count > 0 ? options[0].info : null;
            if (best != null)
            {
                Debug.Log("[FreeRoam] Selected vehicle prefab: " + best.gameObject.name);
            }
            else
            {
                Debug.LogWarning("[FreeRoam] No usable VehicleInfo prefab found; using procedural car fallback.");
            }
            return best;
        }

        private bool CreateFromPrefab(VehicleInfo vi)
        {
            try
            {
                if (vi.m_mesh == null || vi.m_material == null) return false;
                Vector3 size = vi.m_generatedInfo != null ? vi.m_generatedInfo.m_size : vi.m_mesh.bounds.size;
                if (size.x < 1f || size.z < 2f)
                {
                    size = vi.m_mesh.bounds.size;
                }
                Width = Mathf.Clamp(size.x, 2.5f, 6f);
                Length = Mathf.Clamp(size.z, 5f, 16f);
                Height = Mathf.Clamp(size.y, 2f, 8f);

                meshObject = new GameObject("VehicleMesh");
                meshObject.transform.SetParent(root.transform, false);
                meshObject.transform.localPosition = Vector3.zero;
                meshObject.transform.localRotation = Quaternion.identity;
                // Some prefab pivots sit at the model's vertical centre; put the wheels on the ground.
                float offsetY = 0f;
                if (vi.m_generatedInfo != null && vi.m_generatedInfo.m_tyres != null && vi.m_generatedInfo.m_tyres.Length > 0)
                {
                    float ride = vi.m_generatedInfo.m_tyres[0].y;
                    if (ride > 0f && ride < Height)
                    {
                        offsetY = 0f;
                    }
                }
                meshObject.transform.localPosition = new Vector3(0f, offsetY, 0f);

                MeshFilter filter = meshObject.AddComponent<MeshFilter>();
                filter.sharedMesh = vi.m_mesh;
                meshRenderer = meshObject.AddComponent<MeshRenderer>();
                meshRenderer.sharedMaterial = vi.m_material;
                meshRenderer.enabled = true;
                meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                meshRenderer.receiveShadows = true;

                block = new MaterialPropertyBlock();
                prefab = vi;
                usingFallback = false;
                SourceName = vi.gameObject.name;
                carColor = new Color(0.78f, 0.13f, 0.11f, 0f);
                Debug.Log("[FreeRoam] Driving vehicle ready: " + SourceName + " size=" + size + " L=" + Length + " W=" + Width);
                UpdateVisuals(0f, 0f, 0f, false, false);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Vehicle prefab setup failed: " + e);
                return false;
            }
        }

        private bool CreateFallback()
        {
            usingFallback = true;
            Width = 3.8f;
            Length = 8.8f;
            Height = 3.1f;

            Material paint = VisualUtil.CreateMaterial(new Color(0.78f, 0.13f, 0.11f), null);
            Material glass = VisualUtil.CreateMaterial(new Color(0.10f, 0.14f, 0.18f), paint);
            Material tyre = VisualUtil.CreateMaterial(new Color(0.06f, 0.06f, 0.07f), paint);
            Material chrome = VisualUtil.CreateMaterial(new Color(0.55f, 0.57f, 0.6f), paint);
            Material lamp = VisualUtil.CreateMaterial(new Color(1f, 0.95f, 0.7f), paint);
            Material tail = VisualUtil.CreateMaterial(new Color(0.9f, 0.08f, 0.06f), paint);

            fallbackChassis = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "Body", new Vector3(0f, 0.95f, 0f), new Vector3(3.7f, 1.05f, 8.6f), Quaternion.identity, paint).transform;
            VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "Cabin", new Vector3(0f, 1.82f, -0.35f), new Vector3(3.15f, 0.95f, 4.2f), Quaternion.identity, glass);
            VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "Roof", new Vector3(0f, 2.33f, -0.35f), new Vector3(3.0f, 0.16f, 3.4f), Quaternion.identity, paint);
            VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "BumperFront", new Vector3(0f, 0.62f, 4.28f), new Vector3(3.5f, 0.34f, 0.3f), Quaternion.identity, chrome);
            VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "BumperRear", new Vector3(0f, 0.62f, -4.28f), new Vector3(3.5f, 0.34f, 0.3f), Quaternion.identity, chrome);

            fallbackHeadlights = new GameObject[2];
            fallbackTaillights = new GameObject[2];
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? -1.25f : 1.25f;
                fallbackHeadlights[i] = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "Headlight" + i, new Vector3(x, 1.02f, 4.3f), new Vector3(0.65f, 0.32f, 0.12f), Quaternion.identity, lamp);
                fallbackTaillights[i] = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cube, "Taillight" + i, new Vector3(x, 1.02f, -4.3f), new Vector3(0.65f, 0.3f, 0.12f), Quaternion.identity, tail);
            }

            fallbackWheels = new Transform[4];
            int w = 0;
            float[] xs = { -1.88f, 1.88f };
            float[] zs = { 2.75f, -2.75f };
            for (int zi = 0; zi < 2; zi++)
            {
                for (int xi = 0; xi < 2; xi++)
                {
                    GameObject wheel = VisualUtil.CreatePrimitivePart(root.transform, PrimitiveType.Cylinder, "Wheel" + w, new Vector3(xs[xi], 0.72f, zs[zi]), new Vector3(1.42f, 0.36f, 1.42f), Quaternion.Euler(0f, 0f, 90f), tyre);
                    fallbackWheels[w] = wheel.transform;
                    w++;
                }
            }

            SourceName = "procedural car";
            Debug.Log("[FreeRoam] Driving vehicle ready: procedural car fallback.");
            return true;
        }

        public void SetVisible(bool visible)
        {
            if (root != null && root.activeSelf != visible)
            {
                root.SetActive(visible);
            }
        }

        public void Cleanup()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
            meshObject = null;
            meshRenderer = null;
            block = null;
            fallbackChassis = null;
            fallbackWheels = null;
            fallbackHeadlights = null;
            fallbackTaillights = null;
            prefab = null;
        }

        public void SetTransform(Vector3 position, Quaternion rotation)
        {
            if (root == null) return;
            root.transform.position = position;
            root.transform.rotation = rotation;
        }

        /// <summary>Updates wheel spin, steering, lights and body roll.</summary>
        public void UpdateVisuals(float steerRadians, float wheelDistance, float speed, bool braking, bool lightsOn)
        {
            if (root == null) return;
            if (usingFallback)
            {
                if (fallbackWheels != null)
                {
                    float spin = (wheelDistance / 0.71f) * Mathf.Rad2Deg;
                    for (int i = 0; i < fallbackWheels.Length; i++)
                    {
                        Transform wheel = fallbackWheels[i];
                        if (wheel == null) continue;
                        bool front = i < 2;
                        // Cylinder axis is local X after the Z rotation; roll around local Y.
                        wheel.localRotation = Quaternion.Euler(0f, front ? steerRadians * Mathf.Rad2Deg : 0f, 0f) * Quaternion.Euler(0f, 0f, 90f) * Quaternion.Euler(0f, spin, 0f);
                    }
                }
                if (fallbackHeadlights != null)
                {
                    for (int i = 0; i < fallbackHeadlights.Length; i++)
                    {
                        if (fallbackHeadlights[i] != null && fallbackHeadlights[i].activeSelf != lightsOn) fallbackHeadlights[i].SetActive(lightsOn);
                    }
                }
                if (fallbackTaillights != null)
                {
                    bool tailOn = braking || lightsOn;
                    for (int i = 0; i < fallbackTaillights.Length; i++)
                    {
                        if (fallbackTaillights[i] != null && fallbackTaillights[i].activeSelf != tailOn) fallbackTaillights[i].SetActive(tailOn);
                    }
                }
                return;
            }
            if (meshRenderer == null || block == null) return;
            try
            {
                block.Clear();
                if (meshRenderer.sharedMaterial != null && meshRenderer.sharedMaterial.HasProperty("_Color"))
                {
                    block.SetColor(idColor, carColor);
                }
                block.SetVector(idTyrePosition, new Vector4(steerRadians, wheelDistance, 0f, 0f));
                block.SetMatrix(idTyreMatrix, Matrix4x4.identity);
                block.SetVector(idLightState, new Vector4(lightsOn ? 5f : 0f, braking ? 5f : (lightsOn ? 0.5f : 0f), 0f, 0f));
                meshRenderer.SetPropertyBlock(block);
            }
            catch (Exception e)
            {
                Debug.LogError("[FreeRoam] Vehicle visual update failed: " + e);
            }
        }
    }
}
