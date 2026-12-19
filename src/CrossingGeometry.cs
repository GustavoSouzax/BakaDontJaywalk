using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace BakaDontJaywalk
{
    public partial class Crossings
    {
        internal bool CrossingLane(Entity e)
        {
            if (!Live(e) || !EntityManager.HasComponent<PedestrianLane>(e)
                || !EntityManager.HasComponent<Owner>(e) || !EntityManager.HasComponent<Curve>(e))
                return false;
            var flags = EntityManager.GetComponentData<PedestrianLane>(e).m_Flags;
            return (flags & (PedestrianLaneFlags.Crosswalk | PedestrianLaneFlags.Unsafe)) != 0;
        }

        internal bool BlocksLane(Entity lane)
        {
            if (!CrossingLane(lane)) return false;
            var owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            if (IsRoad(owner))
                return Blocked(new Target(owner, RoadPart.Interior)) && TargetOf(lane).Valid;
            if (!Live(owner) || !EntityManager.HasBuffer<ConnectedEdge>(owner)) return false;
            var edges = EntityManager.GetBuffer<ConnectedEdge>(owner, true);
            for (int i = 0; i < edges.Length; i++)
                if (EntityManager.HasComponent<CrossingRestriction>(edges[i].m_Edge))
                    return Blocked(TargetOf(lane));
            return false;
        }

        // Match each crossing to the approach it cuts across. A central crossing or
        // two equally plausible approaches have no unique target.
        internal Target TargetOf(Entity lane)
        {
            if (!CrossingLane(lane)) return default;
            Entity owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            var curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
            var flags = EntityManager.GetComponentData<PedestrianLane>(lane).m_Flags;
            bool marked = (flags & PedestrianLaneFlags.Crosswalk) != 0;
            if (!marked && (flags & PedestrianLaneFlags.SideConnection) != 0) return default;
            if (IsRoad(owner))
            {
                if (!marked && !CrossesRoad(lane, owner, curve, EntityManager.GetComponentData<Curve>(owner).m_Bezier))
                    return default;
                return new Target(owner, RoadPart.Interior);
            }
            if (!Live(owner) || !EntityManager.HasComponent<Node>(owner)
                || !EntityManager.HasBuffer<ConnectedEdge>(owner)) return default;

            float2 across = math.normalizesafe(curve.d.xz - curve.a.xz);
            float2 offset = MathUtils.Position(curve, 0.5f).xz
                - EntityManager.GetComponentData<Node>(owner).m_Position.xz;
            if (math.lengthsq(offset) < 0.25f) return default;
            float2 radial = math.normalize(offset);

            Target best = default;
            float first = -10f, second = -10f;
            var edges = EntityManager.GetBuffer<ConnectedEdge>(owner, true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity road = edges[i].m_Edge;
                if (!IsRoad(road)) continue;
                var edge = EntityManager.GetComponentData<Edge>(road);
                if ((edge.m_Start == owner) == (edge.m_End == owner)) continue;
                var roadCurve = EntityManager.GetComponentData<Curve>(road).m_Bezier;
                bool start = edge.m_Start == owner;
                float2 tangent = start ? roadCurve.b.xz - roadCurve.a.xz : roadCurve.c.xz - roadCurve.d.xz;
                float2 direction = math.normalizesafe(tangent);
                float forward = math.dot(radial, direction);
                float skew = math.abs(math.dot(across, direction));
                if (forward <= 0.15f || skew > 0.72f) continue;
                if (!marked && !CrossesRoad(lane, owner, curve, roadCurve)) continue;
                float score = forward - skew;
                if (score > first)
                {
                    second = first;
                    first = score;
                    best = new Target(road, start ? RoadPart.Start : RoadPart.End);
                }
                else second = math.max(second, score);
            }
            return first - second > 0.12f ? best : default;
        }

        // Unsafe is also used for non-crossing links. A dead end on the median
        // qualifies only if the graph actually connects it to the opposite side.
        private bool CrossesRoad(Entity lane, Entity owner, Bezier4x3 link, Bezier4x3 road)
        {
            if (CrossingGeometry.CrossesRoad(link, road)) return true;
            if (!EntityManager.HasComponent<Lane>(lane) || !EntityManager.HasBuffer<SubLane>(owner)) return false;

            bool start = CrossingGeometry.AtMedian(link.a, road);
            bool end = CrossingGeometry.AtMedian(link.d, road);
            if (start == end) return false;
            var path = EntityManager.GetComponentData<Lane>(lane);
            var joint = start ? path.m_StartNode : path.m_EndNode;
            if (joint.Equals(default(Game.Pathfind.PathNode))) return false;
            var siblings = EntityManager.GetBuffer<SubLane>(owner, true);
            for (int i = 0; i < siblings.Length; i++)
            {
                var other = siblings[i].m_SubLane;
                if (other == lane || !CrossingLane(other) || !EntityManager.HasComponent<Lane>(other)
                    || EntityManager.GetComponentData<Owner>(other).m_Owner != owner) continue;
                var flags = EntityManager.GetComponentData<PedestrianLane>(other).m_Flags;
                if ((flags & PedestrianLaneFlags.SideConnection) != 0) continue;
                var peer = EntityManager.GetComponentData<Lane>(other);
                bool peerStart = joint.Equals(peer.m_StartNode);
                if (peerStart == joint.Equals(peer.m_EndNode)) continue;
                var continuation = EntityManager.GetComponentData<Curve>(other).m_Bezier;
                if (CrossingGeometry.CrossesMedian(link, start, continuation, peerStart, road)) return true;
            }
            return false;
        }
    }

    internal static class CrossingGeometry
    {
        private const float MedianTolerance = 0.5f;
        private const float MaxHeightDifference = 2.5f;

        private static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        // Work in segment parameters. Comparing the rounded intersection point
        // with a zero-width bounding box can miss axis-aligned crossings.
        private static bool TryIntersection(Bezier4x3 link, Bezier4x3 road, out float3 point, out float2 normal)
        {
            const int roadSteps = 32, linkSteps = 16;
            var min = math.min(math.min(link.a.xz, link.b.xz), math.min(link.c.xz, link.d.xz));
            var max = math.max(math.max(link.a.xz, link.b.xz), math.max(link.c.xz, link.d.xz));
            float3 a = road.a;
            for (int i = 1; i <= roadSteps; i++)
            {
                float3 b = MathUtils.Position(road, i / (float)roadSteps);
                if (math.all(math.max(a.xz, b.xz) >= min) && math.all(math.min(a.xz, b.xz) <= max))
                {
                    float2 along = b.xz - a.xz;
                    float3 c = link.a;
                    for (int j = 1; j <= linkSteps; j++)
                    {
                        float3 d = MathUtils.Position(link, j / (float)linkSteps);
                        float2 across = d.xz - c.xz;
                        float det = Cross(along, across);
                        if (math.abs(det) > 1e-6f)
                        {
                            float u = Cross(c.xz - a.xz, across) / det;
                            float v = Cross(c.xz - a.xz, along) / det;
                            if (u >= 0f && u <= 1f && v >= 0f && v <= 1f
                                && math.abs(math.lerp(a.y, b.y, u) - math.lerp(c.y, d.y, v)) < MaxHeightDifference)
                            {
                                point = math.lerp(a, b, u);
                                normal = math.normalizesafe(new float2(-along.y, along.x));
                                return true;
                            }
                        }
                        c = d;
                    }
                }
                a = b;
            }
            point = default;
            normal = default;
            return false;
        }

        private static bool OppositeSides(float3 a, float3 b, float3 point, float2 normal)
        {
            float left = math.dot(a.xz - point.xz, normal);
            float right = math.dot(b.xz - point.xz, normal);
            return left * right < 0f && math.min(math.abs(left), math.abs(right)) > MedianTolerance;
        }

        internal static bool CrossesRoad(Bezier4x3 link, Bezier4x3 road) =>
            TryIntersection(link, road, out var point, out var normal)
            && OppositeSides(link.a, link.d, point, normal);

        internal static bool AtMedian(float3 endpoint, Bezier4x3 road) =>
            MathUtils.Distance(road.xz, endpoint.xz, out float t) <= MedianTolerance
            && math.abs(endpoint.y - MathUtils.Position(road, t).y) < MaxHeightDifference;

        internal static bool CrossesMedian(Bezier4x3 first, bool firstStart, Bezier4x3 second, bool secondStart,
            Bezier4x3 road)
        {
            var joint = firstStart ? first.a : first.d;
            var peer = secondStart ? second.a : second.d;
            if (math.distancesq(joint, peer) > 0.1f * 0.1f) return false;
            if (!TryIntersection(first, road, out var point, out var normal)
                && !TryIntersection(second, road, out point, out normal)) return false;
            return math.distancesq(joint.xz, point.xz) <= MedianTolerance * MedianTolerance
                && OppositeSides(firstStart ? first.d : first.a, secondStart ? second.d : second.a, point, normal);
        }
    }
}
