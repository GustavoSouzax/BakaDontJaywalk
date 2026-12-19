using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace BakaDontJaywalk
{
    public partial class CrossingTool
    {
        private readonly List<Marker> markers = new List<Marker>();
        private readonly Plane[] planes = new Plane[6];
        private int cacheRevision = -1;
        private static readonly Color Red = new Color(1f, 0.24f, 0.16f);

        private readonly struct Marker
        {
            internal readonly Bezier4x3 Curve;
            internal readonly Bounds Bounds;
            internal readonly bool Point;

            internal Marker(Bezier4x3 curve, bool point = false)
            {
                Curve = curve;
                Point = point;
                var bounds = new Bounds(curve.a, Vector3.zero);
                if (!point)
                {
                    bounds.Encapsulate((Vector3)curve.b);
                    bounds.Encapsulate((Vector3)curve.c);
                    bounds.Encapsulate((Vector3)curve.d);
                }
                bounds.Expand(4f);
                Bounds = bounds;
            }

            internal void Draw(OverlayRenderSystem.Buffer overlay, Color color, float width)
            {
                if (Point) overlay.DrawCircle(color, Curve.a, 2f * width);
                else DrawDots(overlay, Curve, color, width);
            }
        }

        private void DrawBlocked(OverlayRenderSystem.Buffer overlay)
        {
            if (!rules.HasRules) return;
            if (cacheRevision != rules.Revision)
            {
                markers.Clear();
                using (var roads = rules.GetRestrictedRoads())
                {
                    foreach (var road in roads)
                    {
                        if (!rules.IsRoad(road)) continue;
                        var parts = EntityManager.GetComponentData<CrossingRestriction>(road).Parts;
                        foreach (RoadPart part in Target.AllParts)
                            if ((parts & part) != 0) DrawTarget(overlay, new Target(road, part), Red, 1.6f, true);
                    }
                }
                cacheRevision = rules.Revision;
            }
            var camera = cameras.activeCamera;
            if (camera != null) GeometryUtility.CalculateFrustumPlanes(camera, planes);
            foreach (var marker in markers)
                if (camera == null || GeometryUtility.TestPlanesAABB(planes, marker.Bounds))
                    marker.Draw(overlay, Red, 1.6f);
        }

        private void DrawTarget(OverlayRenderSystem.Buffer overlay, Target target, Color color, float width, bool cache = false)
        {
            var road = EntityManager.GetComponentData<Curve>(target.Road).m_Bezier;
            if (target.Part == RoadPart.Interior)
            {
                if (cache) markers.Add(new Marker(road));
                else DrawDots(overlay, road, color, width);
                return;
            }
            rules.Collect(target, lanes);
            foreach (var lane in lanes)
            {
                var curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
                if (cache) markers.Add(new Marker(curve));
                else DrawDots(overlay, curve, color, width);
            }
            if (lanes.Count != 0) return;
            // A road upgrade can temporarily leave an end with no connections.
            if (target.Part == RoadPart.End) road.a = road.d;
            if (cache) markers.Add(new Marker(road, true));
            else overlay.DrawCircle(color, road.a, 2f * width);
        }

        private static void DrawDots(OverlayRenderSystem.Buffer overlay, Bezier4x3 curve, Color color, float diameter)
        {
            // Use the same positions for the red and cyan layers, including on short crossings.
            float length = math.distance(curve.a, curve.b) + math.distance(curve.b, curve.c)
                + math.distance(curve.c, curve.d);
            int intervals = math.clamp((int)(length / 2.8f), 1, 16);
            for (int i = 0; i <= intervals; i++)
                overlay.DrawCircle(color, MathUtils.Position(curve, (float)i / intervals), diameter);
        }
    }
}
