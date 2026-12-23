using System;
using System.Collections.Generic;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Circular, heading-up minimap of the road network around the player, drawn in the HUD.
    /// </summary>
    public class RadialMap
    {
        private const int Size = 256;
        private const float RadiusMeters = 220f;
        private const float CellSize = 64f;
        private const int GridRes = 270;


        private static readonly Color Background = new Color(0.03f, 0.05f, 0.08f, 0.72f);
        private static readonly Color RoadColor = new Color(0.85f, 0.87f, 0.9f, 0.95f);
        private static readonly Color PathColor = new Color(0.55f, 0.6f, 0.66f, 0.8f);
        private static readonly Color RouteColor = new Color(0.2f, 0.7f, 1f, 1f);
        private static readonly Color WaypointColor = new Color(1f, 0.35f, 0.8f, 1f);

        public bool Visible = true;
        public List<Vector3> Route;
        public bool HasWaypoint;
        public Vector3 Waypoint;

        private Texture2D texture;
        private Texture2D ringTexture;
        private Texture2D arrowTexture;
        private GUIStyle northStyle;
        private Color[] pixels;
        private float nextBuild;

        public void Update(Vector3 center, float yaw)
        {
            if (!Visible) return;
            if (Time.unscaledTime < nextBuild) return;
            float hz = Mathf.Clamp(Mod.MapRefreshRate, 1f, 60f);
            nextBuild = Time.unscaledTime + 1f / hz;
            Build(center, yaw);
        }

        public void Draw(Rect rect, float yaw)
        {
            if (texture == null) return;
            EnsureDecor();

            GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill, true);
            GUI.color = new Color(1f, 1f, 1f, 0.85f);
            GUI.DrawTexture(rect, ringTexture, ScaleMode.StretchToFill, true);

            // North marker on the rim.
            float yawRad = yaw * Mathf.Deg2Rad;
            float u = -Mathf.Sin(yawRad);
            float v = Mathf.Cos(yawRad);
            Vector2 north = new Vector2(rect.center.x + u * (rect.width * 0.5f - 12f), rect.center.y - v * (rect.height * 0.5f - 12f));
            GUI.color = new Color(1f, 0.45f, 0.4f, 0.95f);
            GUI.Label(new Rect(north.x - 12f, north.y - 10f, 24f, 20f), "N", northStyle);

            // Player arrow, always pointing up because the map rotates with the heading.
            GUI.color = new Color(1f, 0.9f, 0.35f, 1f);
            GUI.DrawTexture(new Rect(rect.center.x - 11f, rect.center.y - 11f, 22f, 22f), arrowTexture, ScaleMode.StretchToFill, true);
            GUI.color = Color.white;
        }

        private void EnsureDecor()
        {
            if (ringTexture == null) ringTexture = MakeRing(Size, Size * 0.5f - 3f, 2f);
            if (arrowTexture == null) arrowTexture = MakeArrow(32);
            if (northStyle == null)
            {
                northStyle = new GUIStyle(GUI.skin.label);
                northStyle.fontSize = 14;
                northStyle.fontStyle = FontStyle.Bold;
                northStyle.alignment = TextAnchor.MiddleCenter;
            }
        }

        private void Build(Vector3 center, float yaw)
        {
            if (texture == null)
            {
                texture = new Texture2D(Size, Size, TextureFormat.ARGB32, false);
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Bilinear;
                texture.hideFlags = HideFlags.HideAndDontSave;
                pixels = new Color[Size * Size];
            }

            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(0f, 0f, 0f, 0f);

            float half = Size * 0.5f;
            float radiusPx = half - 4f;
            float r2 = radiusPx * radiusPx;
            for (int y = 0; y < Size; y++)
            {
                float dy = y + 0.5f - half;
                for (int x = 0; x < Size; x++)
                {
                    float dx = x + 0.5f - half;
                    if (dx * dx + dy * dy <= r2) pixels[y * Size + x] = Background;
                }
            }

            NetManager nm = Singleton<NetManager>.instance;
            if (nm == null)
            {
                texture.SetPixels(pixels);
                texture.Apply(false);
                return;
            }

            float yawRad = yaw * Mathf.Deg2Rad;
            float cos = Mathf.Cos(yawRad);
            float sin = Mathf.Sin(yawRad);
            float scale = half / RadiusMeters;
            int cx = Mathf.Clamp((int)(center.x / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int cz = Mathf.Clamp((int)(center.z / CellSize + GridRes * 0.5f), 0, GridRes - 1);
            int cellRadius = Mathf.CeilToInt(RadiusMeters / CellSize) + 1;

            for (int gz = Mathf.Max(0, cz - cellRadius); gz <= Mathf.Min(GridRes - 1, cz + cellRadius); gz++)
            {
                for (int gx = Mathf.Max(0, cx - cellRadius); gx <= Mathf.Min(GridRes - 1, cx + cellRadius); gx++)
                {
                    ushort id = nm.m_segmentGrid[gz * GridRes + gx];
                    int guard = 0;
                    while (id != 0 && guard++ < 36864)
                    {
                        NetSegment seg = nm.m_segments.m_buffer[id];
                        ushort next = seg.m_nextGridSegment;
                        DrawSegment(nm, id, ref seg, center, cos, sin, scale, half, radiusPx);
                        id = next;
                    }
                }
            }

            DrawRoute(center, cos, sin, scale, half, radiusPx);

            texture.SetPixels(pixels);
            texture.Apply(false);
        }

        private void DrawRoute(Vector3 center, float cos, float sin, float scale, float half, float radiusPx)
        {
            if (Route != null && Route.Count > 1)
            {
                Vector2 prev = Project(Route[0], center, cos, sin, scale, half);
                for (int i = 1; i < Route.Count; i++)
                {
                    Vector2 cur = Project(Route[i], center, cos, sin, scale, half);
                    DrawLine(prev, cur, 2.5f, RouteColor, half, radiusPx);
                    prev = cur;
                }
            }
            if (HasWaypoint)
            {
                Vector2 p = Project(Waypoint, center, cos, sin, scale, half);
                StampAt(p, 4, WaypointColor, half, radiusPx);
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI * 2f / 16f;
                    StampAt(p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 8f, 1, WaypointColor, half, radiusPx);
                }
            }
        }

        private void DrawSegment(NetManager nm, ushort id, ref NetSegment seg, Vector3 center, float cos, float sin, float scale, float half, float radiusPx)
        {
            if ((seg.m_flags & NetSegment.Flags.Created) == 0) return;
            if ((seg.m_flags & (NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed)) != 0) return;

            NetInfo info = seg.Info;
            if (info == null) return;
            if (info.m_netAI != null && info.m_netAI.IsUnderground()) return;

            bool vehicleLanes = HasCarLane(info);
            bool walkway = HasPedestrianLane(info);
            if (!vehicleLanes && !walkway) return;
            Color color = vehicleLanes ? RoadColor : PathColor;
            float widthPx = Mathf.Clamp(info.m_halfWidth * 2f * scale, 1f, 5f);
            if (!vehicleLanes) widthPx = Mathf.Min(widthPx, 1.5f);

            Bezier3 bezier;
            try
            {
                bezier = seg.GenerateBezier(id, seg.m_startNode);
            }
            catch
            {
                return;
            }

            // Run the centre line all the way into both node centres so adjoining roads merge.
            Vector2 nodeStart = Project(nm.m_nodes.m_buffer[seg.m_startNode].m_position, center, cos, sin, scale, half);
            Vector2 nodeEnd = Project(nm.m_nodes.m_buffer[seg.m_endNode].m_position, center, cos, sin, scale, half);
            Vector2 prev = nodeStart;
            for (int i = 0; i <= 16; i++)
            {
                Vector2 cur = Project(bezier.Position(i / 16f), center, cos, sin, scale, half);
                DrawLine(prev, cur, widthPx, color, half, radiusPx);
                prev = cur;
            }
            DrawLine(prev, nodeEnd, widthPx, color, half, radiusPx);
            int stamp = Mathf.Max(1, Mathf.RoundToInt(widthPx * 0.5f));
            StampAt(nodeStart, stamp, color, half, radiusPx);
            StampAt(nodeEnd, stamp, color, half, radiusPx);
        }

        private static bool HasCarLane(NetInfo info)
        {
            if (info.m_lanes == null) return false;
            for (int i = 0; i < info.m_lanes.Length; i++)
            {
                NetInfo.Lane lane = info.m_lanes[i];
                if ((lane.m_laneType & NetInfo.LaneType.Vehicle) != 0 &&
                    (lane.m_vehicleType & VehicleInfo.VehicleType.Car) != 0) return true;
            }
            return false;
        }

        private static bool HasPedestrianLane(NetInfo info)
        {
            if (info.m_lanes == null) return false;
            for (int i = 0; i < info.m_lanes.Length; i++)
            {
                if ((info.m_lanes[i].m_laneType & NetInfo.LaneType.Pedestrian) != 0) return true;
            }
            return false;
        }

        private void StampAt(Vector2 point, int stamp, Color color, float half, float radiusPx)
        {
            Stamp(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), stamp, color, half, radiusPx);
        }

        private static Vector2 Project(Vector3 world, Vector3 center, float cos, float sin, float scale, float half)
        {
            float dx = world.x - center.x;
            float dz = world.z - center.z;
            // Heading-up: forward maps to +y in texture space.
            float u = dx * cos - dz * sin;
            float v = dx * sin + dz * cos;
            return new Vector2(half + u * scale, half + v * scale);
        }

        private void DrawLine(Vector2 a, Vector2 b, float width, Color color, float half, float radiusPx)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(dx * dx + dy * dy)));
            int stamp = Mathf.Max(0, Mathf.RoundToInt(width * 0.5f));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                int px = Mathf.RoundToInt(a.x + dx * t);
                int py = Mathf.RoundToInt(a.y + dy * t);
                Stamp(px, py, stamp, color, half, radiusPx);
            }
        }

        private void Stamp(int px, int py, int stamp, Color color, float half, float radiusPx)
        {
            float limit = radiusPx * radiusPx;
            for (int oy = -stamp; oy <= stamp; oy++)
            {
                int y = py + oy;
                if (y < 0 || y >= Size) continue;
                float dy = y + 0.5f - half;
                for (int ox = -stamp; ox <= stamp; ox++)
                {
                    if (ox * ox + oy * oy > stamp * stamp + 1) continue;
                    int x = px + ox;
                    if (x < 0 || x >= Size) continue;
                    float dx = x + 0.5f - half;
                    if (dx * dx + dy * dy > limit) continue;
                    int index = y * Size + x;
                    Color existing = pixels[index];
                    pixels[index] = Color.Lerp(existing, color, color.a);
                }
            }
        }

        private static Texture2D MakeRing(int size, float radius, float thickness)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            Color clear = new Color(1f, 1f, 1f, 0f);
            Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    tex.SetPixel(x, y, Mathf.Abs(d - radius) <= thickness ? Color.white : clear);
                }
            }
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        private static Texture2D MakeArrow(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            Color clear = new Color(1f, 1f, 1f, 0f);
            Vector2 a = new Vector2(size * 0.5f, size * 0.9f);
            Vector2 b = new Vector2(size * 0.18f, size * 0.12f);
            Vector2 c = new Vector2(size * 0.5f, size * 0.35f);
            Vector2 d = new Vector2(size * 0.82f, size * 0.12f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    bool inside = PointInTriangle(p, a, b, c) || PointInTriangle(p, a, c, d);
                    tex.SetPixel(x, y, inside ? Color.white : clear);
                }
            }
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Sign(p, a, b);
            float d2 = Sign(p, b, c);
            float d3 = Sign(p, c, a);
            bool hasNeg = d1 < 0f || d2 < 0f || d3 < 0f;
            bool hasPos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(hasNeg && hasPos);
        }

        private static float Sign(Vector2 p1, Vector2 p2, Vector2 p3)
        {
            return (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
        }
    }
}
