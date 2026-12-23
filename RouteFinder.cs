using System;
using System.Collections.Generic;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// A* route search over the city's road network, used for the waypoint line on the map.
    /// Both ends are snapped onto real lanes and the partial lane geometry is included, so the
    /// drawn route never jumps across a block.
    /// </summary>
    public static class RouteFinder
    {
        private const int MaxIterations = 400000;
        private const float MaxSpeedEstimate = 50f;
        private const float CellSize = 64f;
        private const int GridRes = 270;
        private const int MaxCandidates = 4;

        private struct LaneSnap
        {
            public bool valid;
            public Vector3 position;
            public ushort segment;
            public uint lane;
            public int laneIndex;
            public float offset;
        }

        public static bool FindRoute(Vector3 start, Vector3 target, out List<Vector3> points, out float distance)
        {
            points = null;
            distance = 0f;
            NetManager nm = Singleton<NetManager>.instance;
            if (nm == null) return false;

            LaneSnap startSnap;
            LaneSnap targetSnap;
            bool hasStartSnap = TrySnapToLane(nm, start, out startSnap);
            bool hasTargetSnap = TrySnapToLane(nm, target, out targetSnap);

            // Same lane: follow it directly when travelling in its own direction.
            if (hasStartSnap && hasTargetSnap && startSnap.lane == targetSnap.lane && startSnap.offset <= targetSnap.offset)
            {
                points = new List<Vector3>();
                points.Add(start);
                points.Add(startSnap.position);
                AppendLaneSpan(nm, startSnap.lane, startSnap.offset, targetSnap.offset, points);
                points.Add(target);
                distance = PolylineLength(points);
                Debug.Log("[FreeRoam] Route: " + Mathf.RoundToInt(distance) + " m (direct lane).");
                return true;
            }

            List<ushort> startNodes = hasStartSnap ? GetStartNodes(nm, startSnap) : FindNearestNodes(nm, start);
            if (startNodes.Count == 0) return false;

            HashSet<ushort> targetNodes = new HashSet<ushort>();
            if (hasTargetSnap)
            {
                foreach (ushort n in GetTargetNodes(nm, targetSnap)) targetNodes.Add(n);
            }
            else
            {
                foreach (ushort n in FindNearestNodes(nm, target)) targetNodes.Add(n);
            }
            if (targetNodes.Count == 0) return false;

            for (int i = 0; i < startNodes.Count; i++)
            {
                ushort startNode = startNodes[i];
                List<ushort> nodePath;
                List<ushort> segmentPath;
                if (!TryAStar(nm, startNode, targetNodes, out nodePath, out segmentPath)) continue;

                points = new List<Vector3>();
                points.Add(start);
                if (hasStartSnap)
                {
                    points.Add(startSnap.position);
                    AppendLaneToNode(nm, startSnap, startNode, points);
                }
                else
                {
                    points.Add(nm.m_nodes.m_buffer[startNode].m_position);
                }

                for (int step = 0; step < segmentPath.Count; step++)
                {
                    ushort segmentId = segmentPath[step];
                    ushort fromNode = nodePath[step];
                    NetSegment segment = nm.m_segments.m_buffer[segmentId];
                    points.Add(nm.m_nodes.m_buffer[fromNode].m_position);
                    try
                    {
                        Bezier3 bezier = segment.GenerateBezier(segmentId, fromNode);
                        for (int k = 1; k <= 8; k++) points.Add(bezier.Position(k / 8f));
                    }
                    catch
                    {
                        points.Add(nm.m_nodes.m_buffer[nodePath[step + 1]].m_position);
                    }
                }

                ushort lastNode = nodePath[nodePath.Count - 1];
                points.Add(nm.m_nodes.m_buffer[lastNode].m_position);
                if (hasTargetSnap)
                {
                    AppendNodeToLane(nm, targetSnap, lastNode, points);
                }
                points.Add(target);
                distance = PolylineLength(points);
                Debug.Log("[FreeRoam] Route: " + Mathf.RoundToInt(distance) + " m over " + segmentPath.Count + " segments.");
                return true;
            }

            Debug.Log("[FreeRoam] Route failed. starts=" + startNodes.Count + " targets=" + targetNodes.Count);
            return false;
        }

        // ------------------------------------------------------------ lane helpers

        private static void AppendLaneSpan(NetManager nm, uint laneId, float from, float to, List<Vector3> points)
        {
            if (Mathf.Abs(to - from) < 0.001f) return;
            NetLane lane = nm.m_lanes.m_buffer[laneId];
            const int steps = 12;
            for (int i = 1; i <= steps; i++)
            {
                float t = Mathf.Lerp(from, to, i / (float)steps);
                points.Add(lane.m_bezier.Position(t));
            }
        }

        private static float NodeOffset(NetManager nm, LaneSnap snap, ushort node)
        {
            NetSegment segment = nm.m_segments.m_buffer[snap.segment];
            NetLane lane = nm.m_lanes.m_buffer[snap.lane];
            bool offset0IsStart = (((NetLane.Flags)lane.m_flags & NetLane.Flags.Inverted) == 0);
            bool atZero = (node == segment.m_startNode) == offset0IsStart;
            return atZero ? 0f : 1f;
        }

        private static void AppendLaneToNode(NetManager nm, LaneSnap snap, ushort node, List<Vector3> points)
        {
            AppendLaneSpan(nm, snap.lane, snap.offset, NodeOffset(nm, snap, node), points);
        }

        private static void AppendNodeToLane(NetManager nm, LaneSnap snap, ushort node, List<Vector3> points)
        {
            AppendLaneSpan(nm, snap.lane, NodeOffset(nm, snap, node), snap.offset, points);
        }

        private static void LaneDirections(NetSegment segment, NetInfo.Lane laneInfo, out bool forward, out bool backward)
        {
            NetInfo.Direction both = laneInfo.m_finalDirection & NetInfo.Direction.Both;
            forward = both == NetInfo.Direction.Forward || both == NetInfo.Direction.Both;
            backward = both == NetInfo.Direction.Backward || both == NetInfo.Direction.Both;
            if ((segment.m_flags & NetSegment.Flags.Invert) != 0)
            {
                bool tmp = forward;
                forward = backward;
                backward = tmp;
            }
        }

        /// <summary>Nodes a car can drive to from the snapped lane position.</summary>
        private static List<ushort> GetStartNodes(NetManager nm, LaneSnap snap)
        {
            List<ushort> list = new List<ushort>();
            NetSegment segment = nm.m_segments.m_buffer[snap.segment];
            NetInfo info = segment.Info;
            if (info == null || info.m_lanes == null || snap.laneIndex < 0 || snap.laneIndex >= info.m_lanes.Length)
            {
                AddBothNodes(segment, list);
                return list;
            }
            bool forward;
            bool backward;
            LaneDirections(segment, info.m_lanes[snap.laneIndex], out forward, out backward);
            if (forward) list.Add(segment.m_endNode);
            if (backward) list.Add(segment.m_startNode);
            if (list.Count == 0) AddBothNodes(segment, list);
            return list;
        }

        /// <summary>Nodes from which a car can reach the snapped lane position.</summary>
        private static List<ushort> GetTargetNodes(NetManager nm, LaneSnap snap)
        {
            List<ushort> list = new List<ushort>();
            NetSegment segment = nm.m_segments.m_buffer[snap.segment];
            NetInfo info = segment.Info;
            if (info == null || info.m_lanes == null || snap.laneIndex < 0 || snap.laneIndex >= info.m_lanes.Length)
            {
                AddBothNodes(segment, list);
                return list;
            }
            bool forward;
            bool backward;
            LaneDirections(segment, info.m_lanes[snap.laneIndex], out forward, out backward);
            if (forward) list.Add(segment.m_startNode);
            if (backward) list.Add(segment.m_endNode);
            if (list.Count == 0) AddBothNodes(segment, list);
            return list;
        }

        private static void AddBothNodes(NetSegment segment, List<ushort> list)
        {
            if (segment.m_startNode != 0) list.Add(segment.m_startNode);
            if (segment.m_endNode != 0) list.Add(segment.m_endNode);
        }

        private static float PolylineLength(List<Vector3> points)
        {
            float d = 0f;
            for (int i = 1; i < points.Count; i++) d += Vector3.Distance(points[i - 1], points[i]);
            return d;
        }

        // ------------------------------------------------------------ A*

        private static bool TryAStar(NetManager nm, ushort startNode, HashSet<ushort> targets,
            out List<ushort> nodePath, out List<ushort> segmentPath)
        {
            nodePath = null;
            segmentPath = null;

            Dictionary<ushort, float> gScore = new Dictionary<ushort, float>();
            Dictionary<ushort, ushort> cameFrom = new Dictionary<ushort, ushort>();
            Dictionary<ushort, ushort> cameFromSegment = new Dictionary<ushort, ushort>();
            HashSet<ushort> closed = new HashSet<ushort>();
            MinHeap open = new MinHeap();

            gScore[startNode] = 0f;
            open.Push(startNode, 0f);
            ushort reached = 0;
            int iterations = 0;

            while (open.Count > 0 && iterations++ < MaxIterations)
            {
                ushort current = open.Pop();
                if (!closed.Add(current)) continue;
                if (targets.Contains(current))
                {
                    reached = current;
                    break;
                }

                float g = gScore[current];
                NetNode node = nm.m_nodes.m_buffer[current];
                for (int i = 0; i < 8; i++)
                {
                    ushort segmentId = node.GetSegment(i);
                    if (segmentId == 0) continue;
                    NetSegment segment = nm.m_segments.m_buffer[segmentId];
                    if ((segment.m_flags & NetSegment.Flags.Created) == 0) continue;
                    if ((segment.m_flags & (NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed)) != 0) continue;
                    NetInfo info = segment.Info;
                    if (info == null) continue;
                    if (!HasCarAccess(segment, info)) continue;

                    bool fromStart = segment.m_startNode == current;
                    ushort other = fromStart ? segment.m_endNode : segment.m_startNode;
                    if (other == 0 || other == current) continue;
                    if (!IsDirectionAllowed(segment, info, fromStart)) continue;

                    float speed = Mathf.Max(6f, info.m_averageVehicleLaneSpeed);
                    float length = Mathf.Max(1f, segment.m_averageLength);
                    float dy = Mathf.Abs(nm.m_nodes.m_buffer[other].m_position.y - nm.m_nodes.m_buffer[current].m_position.y);
                    if (dy > 2f + length * 0.35f) continue;

                    float candidate = g + length / speed;
                    float old;
                    if (gScore.TryGetValue(other, out old) && candidate >= old) continue;

                    gScore[other] = candidate;
                    cameFrom[other] = current;
                    cameFromSegment[other] = segmentId;
                    open.Push(other, candidate + Heuristic(nm, other, targets));
                }
            }

            if (reached == 0) return false;

            List<ushort> nodes = new List<ushort>();
            List<ushort> segments = new List<ushort>();
            ushort walk = reached;
            nodes.Add(walk);
            int guard = 0;
            while (walk != startNode && cameFrom.ContainsKey(walk) && guard++ < 200000)
            {
                segments.Add(cameFromSegment[walk]);
                walk = cameFrom[walk];
                nodes.Add(walk);
            }
            if (walk != startNode) return false;
            nodes.Reverse();
            segments.Reverse();
            nodePath = nodes;
            segmentPath = segments;
            return true;
        }

        private static float Heuristic(NetManager nm, ushort node, HashSet<ushort> targets)
        {
            Vector3 p = nm.m_nodes.m_buffer[node].m_position;
            float best = float.MaxValue;
            foreach (ushort target in targets)
            {
                Vector3 q = nm.m_nodes.m_buffer[target].m_position;
                float d = (p - q).sqrMagnitude;
                if (d < best) best = d;
            }
            return Mathf.Sqrt(best) / MaxSpeedEstimate;
        }

        // ------------------------------------------------------------ graph rules

        private static bool IsDirectionAllowed(NetSegment segment, NetInfo info, bool fromStart)
        {
            if (info.m_lanes == null || info.m_lanes.Length == 0) return true;
            int forward = 0;
            int backward = 0;
            for (int i = 0; i < info.m_lanes.Length; i++)
            {
                NetInfo.Lane lane = info.m_lanes[i];
                if ((lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.PublicTransport)) == 0) continue;
                if ((lane.m_vehicleType & VehicleInfo.VehicleType.Car) == 0) continue;
                bool f;
                bool b;
                LaneDirections(segment, lane, out f, out b);
                if (f) forward++;
                if (b) backward++;
            }
            if (forward == 0 && backward == 0) return false;
            return fromStart ? forward > 0 : backward > 0;
        }

        private static bool HasCarAccess(NetSegment segment, NetInfo info)
        {
            if (info == null || info.m_lanes == null) return false;
            if ((segment.m_flags & (NetSegment.Flags.CarBan | NetSegment.Flags.Blocked | NetSegment.Flags.Flooded)) != 0) return false;
            for (int i = 0; i < info.m_lanes.Length; i++)
            {
                NetInfo.Lane lane = info.m_lanes[i];
                if ((lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.PublicTransport)) != 0 &&
                    (lane.m_vehicleType & VehicleInfo.VehicleType.Car) != 0) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ nearest search

        /// <summary>Nearest car-accessible nodes, closest first, searching outward until found.</summary>
        private static List<ushort> FindNearestNodes(NetManager nm, Vector3 point)
        {
            Dictionary<ushort, float> found = new Dictionary<ushort, float>();
            int cx = Mathf.Clamp((int)(point.x / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int cz = Mathf.Clamp((int)(point.z / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int[] radii = { 1, 2, 4, 8, 12 };

            for (int r = 0; r < radii.Length; r++)
            {
                int cellRadius = radii[r];
                for (int gz = Mathf.Max(0, cz - cellRadius); gz <= Mathf.Min(GridRes - 1, cz + cellRadius); gz++)
                {
                    for (int gx = Mathf.Max(0, cx - cellRadius); gx <= Mathf.Min(GridRes - 1, cx + cellRadius); gx++)
                    {
                        ushort id = nm.m_segmentGrid[gz * GridRes + gx];
                        int guard = 0;
                        while (id != 0 && guard++ < 36864)
                        {
                            NetSegment segment = nm.m_segments.m_buffer[id];
                            if ((segment.m_flags & NetSegment.Flags.Created) != 0 &&
                                (segment.m_flags & (NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed)) == 0)
                            {
                                ConsiderNode(nm, segment.m_startNode, point, found);
                                ConsiderNode(nm, segment.m_endNode, point, found);
                            }
                            id = segment.m_nextGridSegment;
                        }
                    }
                }
                if (found.Count >= MaxCandidates) break;
            }

            List<KeyValuePair<ushort, float>> sorted = new List<KeyValuePair<ushort, float>>(found);
            sorted.Sort(delegate(KeyValuePair<ushort, float> a, KeyValuePair<ushort, float> b) { return a.Value.CompareTo(b.Value); });
            List<ushort> result = new List<ushort>();
            for (int i = 0; i < sorted.Count && i < MaxCandidates; i++) result.Add(sorted[i].Key);
            return result;
        }

        private static void ConsiderNode(NetManager nm, ushort candidate, Vector3 point, Dictionary<ushort, float> found)
        {
            if (candidate == 0) return;
            if (found.ContainsKey(candidate)) return;
            Vector3 pos = nm.m_nodes.m_buffer[candidate].m_position;
            // Heavy vertical penalty so a node on a bridge directly overhead does not win
            // over a road at the player's own level.
            float dx = pos.x - point.x;
            float dz = pos.z - point.z;
            float dy = pos.y - point.y;
            // Hard gate: a road on another deck level is not a candidate.
            if (Mathf.Abs(dy) > 8f) return;
            float d = dx * dx + dz * dz + dy * dy * 16f;
            if (!NodeHasCarSegment(nm, candidate)) return;
            found[candidate] = d;
        }

        private static bool NodeHasCarSegment(NetManager nm, ushort nodeId)
        {
            NetNode node = nm.m_nodes.m_buffer[nodeId];
            for (int i = 0; i < 8; i++)
            {
                ushort segmentId = node.GetSegment(i);
                if (segmentId == 0) continue;
                NetSegment segment = nm.m_segments.m_buffer[segmentId];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0) continue;
                if (HasCarAccess(segment, segment.Info)) return true;
            }
            return false;
        }

        /// <summary>Snaps a point onto the nearest car lane, keeping the segment/lane/offset.</summary>
        private static bool TrySnapToLane(NetManager nm, Vector3 point, out LaneSnap snap)
        {
            snap = default(LaneSnap);
            float best = float.MaxValue;
            int cx = Mathf.Clamp((int)(point.x / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int cz = Mathf.Clamp((int)(point.z / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int[] radii = { 1, 2, 4, 8 };
            for (int r = 0; r < radii.Length && !snap.valid; r++)
            {
                int cellRadius = radii[r];
                for (int gz = Mathf.Max(0, cz - cellRadius); gz <= Mathf.Min(GridRes - 1, cz + cellRadius); gz++)
                {
                    for (int gx = Mathf.Max(0, cx - cellRadius); gx <= Mathf.Min(GridRes - 1, cx + cellRadius); gx++)
                    {
                        ushort id = nm.m_segmentGrid[gz * GridRes + gx];
                        int guard = 0;
                        while (id != 0 && guard++ < 36864)
                        {
                            NetSegment segment = nm.m_segments.m_buffer[id];
                            ushort next = segment.m_nextGridSegment;
                            if ((segment.m_flags & NetSegment.Flags.Created) != 0 &&
                                (segment.m_flags & (NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed)) == 0 &&
                                HasCarAccess(segment, segment.Info))
                            {
                                Vector3 lanePos;
                                uint laneId;
                                int laneIndex;
                                float laneOffset;
                                try
                                {
                                    if (segment.GetClosestLanePosition(point,
                                        NetInfo.LaneType.Vehicle | NetInfo.LaneType.PublicTransport,
                                        VehicleInfo.VehicleType.Car,
                                        VehicleInfo.VehicleCategory.PassengerCar | VehicleInfo.VehicleCategory.CargoTruck | VehicleInfo.VehicleCategory.Bus | VehicleInfo.VehicleCategory.Taxi,
                                        out lanePos, out laneId, out laneIndex, out laneOffset))
                                    {
                                        float d = (lanePos - point).sqrMagnitude;
                                        if (d < best)
                                        {
                                            best = d;
                                            snap.valid = true;
                                            snap.position = lanePos;
                                            snap.segment = id;
                                            snap.lane = laneId;
                                            snap.laneIndex = laneIndex;
                                            snap.offset = laneOffset;
                                        }
                                    }
                                }
                                catch { }
                            }
                            id = next;
                        }
                    }
                }
            }
            return snap.valid;
        }

        private class MinHeap
        {
            private readonly List<ushort> nodes = new List<ushort>();
            private readonly List<float> keys = new List<float>();

            public int Count { get { return nodes.Count; } }

            public void Push(ushort node, float key)
            {
                nodes.Add(node);
                keys.Add(key);
                int i = nodes.Count - 1;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (keys[parent] <= keys[i]) break;
                    Swap(parent, i);
                    i = parent;
                }
            }

            public ushort Pop()
            {
                ushort result = nodes[0];
                int last = nodes.Count - 1;
                nodes[0] = nodes[last];
                keys[0] = keys[last];
                nodes.RemoveAt(last);
                keys.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int left = i * 2 + 1;
                    if (left >= nodes.Count) break;
                    int right = left + 1;
                    int min = right < nodes.Count && keys[right] < keys[left] ? right : left;
                    if (keys[i] <= keys[min]) break;
                    Swap(i, min);
                    i = min;
                }
                return result;
            }

            private void Swap(int a, int b)
            {
                ushort n = nodes[a];
                nodes[a] = nodes[b];
                nodes[b] = n;
                float k = keys[a];
                keys[a] = keys[b];
                keys[b] = k;
            }
        }
    }
}
