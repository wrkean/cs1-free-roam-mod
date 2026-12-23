using System;
using System.Collections.Generic;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// A* route search over the city's road network, used for the waypoint line on the map.
    /// </summary>
    public static class RouteFinder
    {
        private const int MaxIterations = 150000;
        private const float MaxSpeedEstimate = 50f;
        private const float CellSize = 64f;
        private const int GridRes = 270;

        public static bool FindRoute(Vector3 start, Vector3 target, out List<Vector3> points, out float distance)
        {
            points = null;
            distance = 0f;
            NetManager nm = Singleton<NetManager>.instance;
            if (nm == null) return false;

            ushort startNode;
            ushort targetNode;
            if (!TryFindNearestNode(nm, start, out startNode)) return false;
            if (!TryFindNearestNode(nm, target, out targetNode)) return false;

            Dictionary<ushort, float> gScore = new Dictionary<ushort, float>();
            Dictionary<ushort, ushort> cameFrom = new Dictionary<ushort, ushort>();
            Dictionary<ushort, ushort> cameFromSegment = new Dictionary<ushort, ushort>();
            HashSet<ushort> closed = new HashSet<ushort>();
            MinHeap open = new MinHeap();

            gScore[startNode] = 0f;
            open.Push(startNode, 0f);
            bool found = startNode == targetNode;
            int iterations = 0;

            while (!found && open.Count > 0 && iterations++ < MaxIterations)
            {
                ushort current = open.Pop();
                if (!closed.Add(current)) continue;
                if (current == targetNode)
                {
                    found = true;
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

                    bool fromStart = segment.m_startNode == current;
                    ushort other = fromStart ? segment.m_endNode : segment.m_startNode;
                    if (other == 0 || other == current) continue;
                    if (!IsDirectionAllowed(info, fromStart)) continue;

                    float speed = Mathf.Max(6f, info.m_averageVehicleLaneSpeed);
                    float length = Mathf.Max(1f, segment.m_averageLength);
                    float candidate = g + length / speed;
                    float old;
                    if (gScore.TryGetValue(other, out old) && candidate >= old) continue;

                    gScore[other] = candidate;
                    cameFrom[other] = current;
                    cameFromSegment[other] = segmentId;
                    open.Push(other, candidate + Heuristic(nm, other, targetNode));
                }
            }

            if (!found) return false;

            List<ushort> nodePath = new List<ushort>();
            ushort walk = targetNode;
            nodePath.Add(walk);
            int guard = 0;
            while (walk != startNode && cameFrom.ContainsKey(walk) && guard++ < 100000)
            {
                walk = cameFrom[walk];
                nodePath.Add(walk);
            }
            if (walk != startNode) return false;
            nodePath.Reverse();

            points = new List<Vector3>();
            points.Add(start);
            distance = Vector3.Distance(start, nm.m_nodes.m_buffer[startNode].m_position);

            for (int i = 1; i < nodePath.Count; i++)
            {
                ushort previous = nodePath[i - 1];
                ushort current = nodePath[i];
                ushort segmentId;
                if (!cameFromSegment.TryGetValue(current, out segmentId)) continue;
                NetSegment segment = nm.m_segments.m_buffer[segmentId];
                distance += segment.m_averageLength;
                try
                {
                    Bezier3 bezier = segment.GenerateBezier(segmentId, previous);
                    for (int k = 1; k <= 8; k++) points.Add(bezier.Position(k / 8f));
                }
                catch
                {
                    points.Add(nm.m_nodes.m_buffer[current].m_position);
                }
            }

            distance += Vector3.Distance(nm.m_nodes.m_buffer[targetNode].m_position, target);
            points.Add(target);
            return true;
        }

        private static float Heuristic(NetManager nm, ushort node, ushort targetNode)
        {
            Vector3 a = nm.m_nodes.m_buffer[node].m_position;
            Vector3 b = nm.m_nodes.m_buffer[targetNode].m_position;
            return Vector3.Distance(a, b) / MaxSpeedEstimate;
        }

        private static bool IsDirectionAllowed(NetInfo info, bool fromStart)
        {
            if (info.m_lanes == null || info.m_lanes.Length == 0) return true;
            int forward = 0;
            int backward = 0;
            for (int i = 0; i < info.m_lanes.Length; i++)
            {
                NetInfo.Lane lane = info.m_lanes[i];
                if ((lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.PublicTransport)) == 0) continue;
                if ((lane.m_vehicleType & VehicleInfo.VehicleType.Car) == 0) continue;
                if (lane.m_direction == NetInfo.Direction.Forward) forward++;
                else if (lane.m_direction == NetInfo.Direction.Backward) backward++;
                else if (lane.m_direction == NetInfo.Direction.Both)
                {
                    forward++;
                    backward++;
                }
            }
            if (forward == 0 && backward == 0) return false;
            return fromStart ? forward > 0 : backward > 0;
        }

        private static bool TryFindNearestNode(NetManager nm, Vector3 point, out ushort node)
        {
            node = 0;
            float best = float.MaxValue;
            int cx = Mathf.Clamp((int)(point.x / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int cz = Mathf.Clamp((int)(point.z / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            const int cellRadius = 2;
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
                            ConsiderNode(nm, segment.m_startNode, point, ref best, ref node);
                            ConsiderNode(nm, segment.m_endNode, point, ref best, ref node);
                        }
                        id = segment.m_nextGridSegment;
                    }
                }
            }
            return node != 0;
        }

        private static void ConsiderNode(NetManager nm, ushort candidate, Vector3 point, ref float best, ref ushort node)
        {
            if (candidate == 0) return;
            Vector3 pos = nm.m_nodes.m_buffer[candidate].m_position;
            float dx = pos.x - point.x;
            float dz = pos.z - point.z;
            float d = dx * dx + dz * dz;
            if (d >= best) return;
            if (!NodeHasCarSegment(nm, candidate)) return;
            best = d;
            node = candidate;
        }

        private static bool NodeHasCarSegment(NetManager nm, ushort nodeId)
        {
            NetNode node = nm.m_nodes.m_buffer[nodeId];
            for (int i = 0; i < 8; i++)
            {
                ushort segmentId = node.GetSegment(i);
                if (segmentId == 0) continue;
                NetInfo info = nm.m_segments.m_buffer[segmentId].Info;
                if (info == null || info.m_lanes == null) continue;
                for (int j = 0; j < info.m_lanes.Length; j++)
                {
                    if ((info.m_lanes[j].m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.PublicTransport)) != 0 &&
                        (info.m_lanes[j].m_vehicleType & VehicleInfo.VehicleType.Car) != 0)
                    {
                        return true;
                    }
                }
            }
            return false;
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
