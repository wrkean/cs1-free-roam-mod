using System;
using System.Collections.Generic;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Finds and takes over vehicles that already exist in the city (traffic and parked cars).
    /// </summary>
    public static class WorldVehicles
    {
        public struct Pick
        {
            public bool parked;
            public ushort id;
            public VehicleInfo info;
            public Vector3 position;
            public Quaternion rotation;
            public string name;
            public float distance;
        }

        private const float CellSize = 32f;
        private const int GridRes = 540;
        private const float CellSizeLarge = 320f;
        private const int GridResLarge = 54;

        public static bool IsDrivableInfo(VehicleInfo info)
        {
            if (info == null) return false;
            if (!info.m_prefabInitialized) return false;
            if ((info.m_vehicleType & VehicleInfo.VehicleType.Car) == 0) return false;
            if (info.m_mesh == null || info.m_material == null || info.m_generatedInfo == null) return false;
            string n = info.gameObject.name.ToLowerInvariant();
            if (n.IndexOf("trailer", StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        private static bool IsActivePickable(ushort id, ref Vehicle v)
        {
            if (id == 0) return false;
            Vehicle.Flags f = v.m_flags;
            if ((f & Vehicle.Flags.Created) == 0) return false;
            if ((f & Vehicle.Flags.Spawned) == 0) return false;
            if ((f & (Vehicle.Flags.Deleted | Vehicle.Flags.Underground | Vehicle.Flags.InsideBuilding | Vehicle.Flags.Transition)) != 0) return false;
            if (v.m_trailingVehicle != 0 || v.m_leadingVehicle != 0) return false;
            return IsDrivableInfo(v.Info);
        }

        private static bool IsParkedPickable(ushort id, ref VehicleParked p)
        {
            if (id == 0) return false;
            if (p.m_flags == 0) return false;
            if ((p.m_flags & (int)VehicleParked.Flags.Deleted) != 0) return false;
            return IsDrivableInfo(p.Info);
        }

        private static string DisplayName(VehicleInfo info)
        {
            if (info == null) return "vehicle";
            try
            {
                string n = info.gameObject.name;
                return string.IsNullOrEmpty(n) ? "vehicle" : n;
            }
            catch
            {
                return "vehicle";
            }
        }

        private static void ConsiderActive(VehicleManager vm, ushort id, Vector3 near, float maxSqr, ref bool found, ref float bestSqr, ref Pick best)
        {
            if (id == 0 || id >= vm.m_vehicles.m_buffer.Length) return;
            Vehicle v = vm.m_vehicles.m_buffer[id];
            if (!IsActivePickable(id, ref v)) return;
            Vehicle.PositionAndRotation pr = v.GetPositionAndRotation(id);
            float dx = pr.position.x - near.x;
            float dz = pr.position.z - near.z;
            if (Mathf.Abs(pr.position.y - near.y) > 4.5f) return;
            float sq = dx * dx + dz * dz;
            if (sq > maxSqr || sq >= bestSqr) return;
            bestSqr = sq;
            best = new Pick
            {
                parked = false,
                id = id,
                info = v.Info,
                position = pr.position,
                rotation = pr.rotation,
                name = DisplayName(v.Info),
                distance = Mathf.Sqrt(sq)
            };
            found = true;
        }

        private static void ConsiderParked(VehicleManager vm, ushort id, Vector3 near, float maxSqr, ref bool found, ref float bestSqr, ref Pick best)
        {
            if (id == 0 || id >= vm.m_parkedVehicles.m_buffer.Length) return;
            VehicleParked p = vm.m_parkedVehicles.m_buffer[id];
            if (!IsParkedPickable(id, ref p)) return;
            float dx = p.m_position.x - near.x;
            float dz = p.m_position.z - near.z;
            if (Mathf.Abs(p.m_position.y - near.y) > 4.5f) return;
            float sq = dx * dx + dz * dz;
            if (sq > maxSqr || sq >= bestSqr) return;
            bestSqr = sq;
            best = new Pick
            {
                parked = true,
                id = id,
                info = p.Info,
                position = p.m_position,
                rotation = p.m_rotation,
                name = DisplayName(p.Info),
                distance = Mathf.Sqrt(sq)
            };
            found = true;
        }

        private static int ClampCell(float pos, float cellSize, int res)
        {
            int c = Mathf.FloorToInt(pos / cellSize + res * 0.5f);
            return Mathf.Clamp(c, 0, res - 1);
        }

        /// <summary>Finds the nearest car (traffic or parked) within maxDistance of a point.</summary>
        public static bool TryFindNearest(Vector3 near, float maxDistance, out Pick best)
        {
            best = default(Pick);
            VehicleManager vm = Singleton<VehicleManager>.instance;
            if (vm == null) return false;

            bool found = false;
            float bestSqr = maxDistance * maxDistance;
            HashSet<ushort> seenActive = new HashSet<ushort>();
            HashSet<ushort> seenParked = new HashSet<ushort>();

            int minX = ClampCell(near.x - maxDistance, CellSize, GridRes);
            int maxX = ClampCell(near.x + maxDistance, CellSize, GridRes);
            int minZ = ClampCell(near.z - maxDistance, CellSize, GridRes);
            int maxZ = ClampCell(near.z + maxDistance, CellSize, GridRes);
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int cell = z * GridRes + x;
                    ushort id = vm.m_vehicleGrid[cell];
                    int guard = 0;
                    while (id != 0 && guard++ < 16384)
                    {
                        ushort next = vm.m_vehicles.m_buffer[id].m_nextGridVehicle;
                        if (seenActive.Add(id)) ConsiderActive(vm, id, near, bestSqr, ref found, ref bestSqr, ref best);
                        id = next;
                    }
                    ushort pid = vm.m_parkedGrid[cell];
                    guard = 0;
                    while (pid != 0 && guard++ < 32768)
                    {
                        ushort next = vm.m_parkedVehicles.m_buffer[pid].m_nextGridParked;
                        if (seenParked.Add(pid)) ConsiderParked(vm, pid, near, bestSqr, ref found, ref bestSqr, ref best);
                        pid = next;
                    }
                }
            }

            int minLX = ClampCell(near.x - maxDistance, CellSizeLarge, GridResLarge);
            int maxLX = ClampCell(near.x + maxDistance, CellSizeLarge, GridResLarge);
            int minLZ = ClampCell(near.z - maxDistance, CellSizeLarge, GridResLarge);
            int maxLZ = ClampCell(near.z + maxDistance, CellSizeLarge, GridResLarge);
            for (int z = minLZ; z <= maxLZ; z++)
            {
                for (int x = minLX; x <= maxLX; x++)
                {
                    ushort id = vm.m_vehicleGrid2[z * GridResLarge + x];
                    int guard = 0;
                    while (id != 0 && guard++ < 16384)
                    {
                        ushort next = vm.m_vehicles.m_buffer[id].m_nextGridVehicle;
                        if (seenActive.Add(id)) ConsiderActive(vm, id, near, bestSqr, ref found, ref bestSqr, ref best);
                        id = next;
                    }
                }
            }
            return found;
        }

        /// <summary>Picks the vehicle under a ray (for click-to-drive).</summary>
        public static bool TryPickAtRay(Ray ray, float maxDistance, out Pick pick)
        {
            pick = default(Pick);
            VehicleManager vm = Singleton<VehicleManager>.instance;
            if (vm == null) return false;

            Segment3 seg = new Segment3(ray.origin, ray.origin + ray.direction * maxDistance);
            Vector3 hit;
            ushort vehicleId;
            ushort parkedId;
            Vehicle.Flags ignoreVehicle = Vehicle.Flags.Deleted | Vehicle.Flags.Underground | Vehicle.Flags.InsideBuilding | Vehicle.Flags.Transition;
            VehicleParked.Flags ignoreParked = VehicleParked.Flags.Deleted;
            bool any;
            try
            {
                any = vm.RayCast(seg, ignoreVehicle, ignoreParked, out hit, out vehicleId, out parkedId);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[FreeRoam] Vehicle raycast failed: " + e.Message);
                return false;
            }
            if (!any) return false;

            if (vehicleId != 0 && vehicleId < vm.m_vehicles.m_buffer.Length)
            {
                Vehicle v = vm.m_vehicles.m_buffer[vehicleId];
                if (IsActivePickable(vehicleId, ref v))
                {
                    Vehicle.PositionAndRotation pr = v.GetPositionAndRotation(vehicleId);
                    pick = new Pick
                    {
                        parked = false,
                        id = vehicleId,
                        info = v.Info,
                        position = pr.position,
                        rotation = pr.rotation,
                        name = DisplayName(v.Info),
                        distance = Vector3.Distance(ray.origin, hit)
                    };
                    return true;
                }
            }
            if (parkedId != 0 && parkedId < vm.m_parkedVehicles.m_buffer.Length)
            {
                VehicleParked p = vm.m_parkedVehicles.m_buffer[parkedId];
                if (IsParkedPickable(parkedId, ref p))
                {
                    pick = new Pick
                    {
                        parked = true,
                        id = parkedId,
                        info = p.Info,
                        position = p.m_position,
                        rotation = p.m_rotation,
                        name = DisplayName(p.Info),
                        distance = Vector3.Distance(ray.origin, hit)
                    };
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Removes the vehicle from the city simulation and returns its current transform so the
        /// player can drive it with the controllable rig instead.
        /// </summary>
        public static bool TryCapture(Pick pick, out Vector3 position, out Quaternion rotation)
        {
            position = pick.position;
            rotation = pick.rotation;
            VehicleManager vm = Singleton<VehicleManager>.instance;
            if (vm == null || pick.info == null || pick.id == 0) return false;

            if (pick.parked)
            {
                if (pick.id >= vm.m_parkedVehicles.m_buffer.Length) return false;
                VehicleParked p = vm.m_parkedVehicles.m_buffer[pick.id];
                if (!IsParkedPickable(pick.id, ref p) || p.Info != pick.info) return false;
                position = p.m_position;
                rotation = p.m_rotation;
                vm.ReleaseParkedVehicle(pick.id);
                return true;
            }

            if (pick.id >= vm.m_vehicles.m_buffer.Length) return false;
            Vehicle v = vm.m_vehicles.m_buffer[pick.id];
            if (!IsActivePickable(pick.id, ref v) || v.Info != pick.info) return false;
            Vehicle.Frame frame = v.GetLastFrameData();
            position = frame.m_position;
            rotation = frame.m_rotation;
            vm.ReleaseVehicle(pick.id);
            return true;
        }
    }
}
