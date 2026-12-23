using System;
using ColossalFramework;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Queries the game's terrain and network data to find walkable / drivable surfaces
    /// and to test for solid building collisions. Inherits ToolBase so that we can use the
    /// game's own static ray caster.
    /// </summary>
    public class Ground : ToolBase
    {
        public struct Sample
        {
            public float height;
            public float terrain;
            public float water;
            public bool onNetwork;
            public float networkHeight;

            public bool IsDeepWater
            {
                get { return water - height > 0.55f; }
            }
        }

        private static RaycastInput MakeCleanInput(Ray ray, float length)
        {
            RaycastInput input = new RaycastInput(ray, length);
            input.m_ignoreTerrain = true;
            // RaycastInput defaults already ignore nodes, segments, buildings, props, trees,
            // vehicles, parked vehicles, citizens, transport, districts, parks and disasters.
            return input;
        }

        /// <summary>
        /// Samples the surface (terrain or road/network, whichever is on top) at x/z, looking
        /// around referenceY so that overpasses far above or tunnels far below are not selected.
        /// </summary>
        public static Sample SampleAt(float x, float z, float referenceY, float up, float down)
        {
            Sample sample = new Sample();
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            Vector3 terrainPos = new Vector3(x, referenceY, z);
            sample.terrain = terrain.SampleDetailHeightSmooth(terrainPos);
            sample.water = terrain.WaterLevel(new Vector2(x, z));
            sample.height = sample.terrain;
            sample.onNetwork = false;
            sample.networkHeight = float.NegativeInfinity;

            float highest = Mathf.Max(referenceY, sample.terrain);
            float lowest = Mathf.Min(referenceY, sample.terrain) - down;
            float top = highest + up;
            float length = Mathf.Max(1f, top - lowest);

            RaycastInput input = MakeCleanInput(new Ray(new Vector3(x, top, z), Vector3.down), length);
            input.m_ignoreSegmentFlags = NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed;
            input.m_ignoreNodeFlags = NetNode.Flags.Deleted | NetNode.Flags.Collapsed;
            input.m_netService.m_service = ItemClass.Service.None;
            input.m_netService.m_subService = ItemClass.SubService.None;
            input.m_netService.m_itemLayers = ItemClass.Layer.None;
            input.m_netService2.m_service = ItemClass.Service.None;
            input.m_netService2.m_subService = ItemClass.SubService.None;
            input.m_netService2.m_itemLayers = ItemClass.Layer.None;
            input.m_netSnap = -1000f;
            input.m_segmentNameOnly = false;

            RaycastOutput output;
            if (RayCast(input, out output) && output.m_netSegment != 0)
            {
                float hitY = output.m_hitPos.y;
                if (hitY > sample.terrain + 0.02f)
                {
                    sample.height = hitY;
                    sample.networkHeight = hitY;
                    sample.onNetwork = true;
                }
            }
            return sample;
        }

        public static float HeightAt(float x, float z, float referenceY)
        {
            return SampleAt(x, z, referenceY, 3.5f, 8f).height;
        }

        /// <summary>
        /// Marches a camera ray against the terrain surface and returns the hit.
        /// </summary>
        private static bool TryRaycastTerrain(Ray ray, out Vector3 hit, out float distance)
        {
            hit = Vector3.zero;
            distance = 0f;
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            if (terrain == null) return false;

            float maxDist = 9000f;
            float prevT = 0f;
            float t = 2f;
            while (t < maxDist)
            {
                Vector3 p = ray.origin + ray.direction * t;
                float diff = p.y - terrain.SampleDetailHeightSmooth(p);
                if (diff <= 0f)
                {
                    float lo = prevT;
                    float hi = t;
                    for (int i = 0; i < 18; i++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        Vector3 mp = ray.origin + ray.direction * mid;
                        float md = mp.y - terrain.SampleDetailHeightSmooth(mp);
                        if (md <= 0f) hi = mid; else lo = mid;
                    }
                    Vector3 hp = ray.origin + ray.direction * hi;
                    if (Mathf.Abs(hp.x) > 8500f || Mathf.Abs(hp.z) > 8500f) return false;
                    hit = hp;
                    distance = hi;
                    return true;
                }
                prevT = t;
                t += Mathf.Max(2f, t * 0.008f);
            }
            return false;
        }

        /// <summary>
        /// Casts a camera ray against terrain and the road network, returning whichever surface
        /// is closest. This lets clicks select an elevated bridge deck instead of the ground below.
        /// </summary>
        public static bool TryRaycastSurface(Ray ray, out Vector3 hit)
        {
            hit = Vector3.zero;
            Vector3 terrainHit;
            float terrainDistance;
            bool hasTerrain = TryRaycastTerrain(ray, out terrainHit, out terrainDistance);

            Vector3 netHit = Vector3.zero;
            float netDistance = float.MaxValue;
            RaycastInput input = MakeCleanInput(ray, 9000f);
            input.m_ignoreSegmentFlags = NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed;
            input.m_ignoreNodeFlags = NetNode.Flags.Deleted | NetNode.Flags.Collapsed;
            input.m_netService.m_service = ItemClass.Service.None;
            input.m_netService.m_subService = ItemClass.SubService.None;
            input.m_netService.m_itemLayers = ItemClass.Layer.None;
            input.m_netService2.m_service = ItemClass.Service.None;
            input.m_netService2.m_subService = ItemClass.SubService.None;
            input.m_netService2.m_itemLayers = ItemClass.Layer.None;
            input.m_netSnap = -1000f;
            input.m_segmentNameOnly = false;
            RaycastOutput output;
            if (RayCast(input, out output) && output.m_netSegment != 0)
            {
                netHit = output.m_hitPos;
                netDistance = Vector3.Distance(ray.origin, netHit);
            }

            if (netDistance < terrainDistance)
            {
                Sample sample = SampleAt(netHit.x, netHit.z, netHit.y + 1f, 2f, 4f);
                if (sample.IsDeepWater) return false;
                hit = new Vector3(netHit.x, Mathf.Max(netHit.y, sample.height), netHit.z);
                return true;
            }
            if (hasTerrain)
            {
                Sample sample = SampleAt(terrainHit.x, terrainHit.z, terrainHit.y + 1f, 2f, 4f);
                if (sample.IsDeepWater) return false;
                hit = new Vector3(terrainHit.x, sample.height, terrainHit.z);
                return true;
            }
            return false;
        }

        /// <summary>Marches a camera ray against the terrain surface.</summary>
        public static bool TryRaycastGround(Ray ray, out Vector3 hit)
        {
            float distance;
            return TryRaycastTerrain(ray, out hit, out distance);
        }

        /// <summary>Returns true if a building lies along the ray within distance.</summary>
        public static bool BuildingBlocked(Vector3 origin, Vector3 direction, float distance, float upOffset)
        {
            float hitDistance;
            return BuildingRay(origin, direction, distance, upOffset, out hitDistance);
        }

        public static bool BuildingRay(Vector3 origin, Vector3 direction, float distance, float upOffset, out float hitDistance)
        {
            hitDistance = distance;
            if (distance <= 0.001f)
            {
                return false;
            }
            Vector3 dir = direction;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f)
            {
                return false;
            }
            dir.Normalize();
            Vector3 start = origin;
            start.y = origin.y + upOffset;
            RaycastInput input = MakeCleanInput(new Ray(start, dir), distance);
            input.m_ignoreBuildingFlags = Building.Flags.Deleted | Building.Flags.Collapsed | Building.Flags.Hidden;

            RaycastOutput output;
            if (RayCast(input, out output) && output.m_building != 0)
            {
                hitDistance = Vector3.Distance(start, output.m_hitPos);
                return true;
            }
            return false;
        }

        public static bool IsClearOfBuildings(Vector3 pos, float radius)
        {
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                if (BuildingBlocked(pos, dir, radius, 1.2f) || BuildingBlocked(pos, dir, radius, 2.4f))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Finds a safe, dry spot near the requested x/z. When preferRoad is true, roads are
        /// selected over ordinary terrain.
        /// </summary>
        public static Vector3 FindSpawn(float centerX, float centerZ, bool preferRoad, out bool onRoad)
        {
            onRoad = false;
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            centerX = Mathf.Clamp(centerX, -8450f, 8450f);
            centerZ = Mathf.Clamp(centerZ, -8450f, 8450f);
            float centerTerrain = terrain.SampleDetailHeightSmooth(new Vector3(centerX, 0f, centerZ));
            Vector3 fallback = new Vector3(centerX, centerTerrain, centerZ);
            Vector3 land = Vector3.zero;
            bool haveLand = false;

            float[] radii = { 0f, 6f, 12f, 20f, 32f, 48f, 70f, 95f, 130f, 175f, 230f, 300f, 400f, 520f };
            for (int r = 0; r < radii.Length; r++)
            {
                int steps = radii[r] <= 0.01f ? 1 : 16;
                for (int s = 0; s < steps; s++)
                {
                    float angle = (s + r * 0.37f) * (Mathf.PI * 2f / steps);
                    float x = centerX + Mathf.Cos(angle) * radii[r];
                    float z = centerZ + Mathf.Sin(angle) * radii[r];
                    if (x < -8450f || x > 8450f || z < -8450f || z > 8450f)
                    {
                        continue;
                    }
                    float t = terrain.SampleDetailHeightSmooth(new Vector3(x, 0f, z));
                    Sample sample = SampleAt(x, z, t + 1f, 3.5f, 4f);
                    if (sample.IsDeepWater)
                    {
                        continue;
                    }
                    Vector3 pos = new Vector3(x, sample.height, z);
                    if (sample.onNetwork)
                    {
                        onRoad = true;
                        return pos;
                    }
                    if (!haveLand)
                    {
                        land = pos;
                        haveLand = true;
                    }
                    if (!preferRoad && IsClearOfBuildings(pos, 1.2f))
                    {
                        return pos;
                    }
                }
            }
            if (haveLand)
            {
                return land;
            }
            return fallback;
        }
    }
}
