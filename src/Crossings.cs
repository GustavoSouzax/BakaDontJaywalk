using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Colossal.Serialization.Entities;
using Unity.Collections;
using Game.Common;
using Game.Net;
using Game.Creatures;
using Game.Pathfind;
using Edge = Game.Net.Edge;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace BakaDontJaywalk
{
    public partial class Crossings : GameSystemBase
    {
        private EntityQuery restrictedRoads, walkers;
        private readonly HashSet<Entity> waitingForGraph = new HashSet<Entity>();
        private readonly HashSet<Entity> reviewLanes = new HashSet<Entity>();
        private readonly HashSet<Entity> pendingWalkers = new HashSet<Entity>();
        private readonly List<Entity> finished = new List<Entity>();
        private bool scanWalkers;
        internal bool HasRules => !restrictedRoads.IsEmptyIgnoreFilter;

        protected override void OnCreate()
        {
            base.OnCreate();
            walkers = GetEntityQuery(ComponentType.ReadOnly<HumanCurrentLane>(), ComponentType.ReadWrite<PathOwner>(),
                ComponentType.ReadOnly<PathElement>(), ComponentType.Exclude<CurrentVehicle>(), ComponentType.Exclude<Deleted>());
            restrictedRoads = GetEntityQuery(ComponentType.ReadOnly<CrossingRestriction>(),
                                             ComponentType.ReadOnly<Road>());
        }

        internal NativeArray<Entity> GetRestrictedRoads() => restrictedRoads.ToEntityArray(Allocator.Temp);

        internal void GraphClosed(Entity lane)
        {
            if (!waitingForGraph.Remove(lane)) return;
            reviewLanes.Add(lane);
            scanWalkers = true;
        }

        protected override void OnUpdate()
        {
            if (!scanWalkers && pendingWalkers.Count == 0) return;
            if (reviewLanes.Count == 0)
            {
                pendingWalkers.Clear();
                scanWalkers = false;
                return;
            }
            int changed = 0;
            if (scanWalkers)
            {
                pendingWalkers.Clear();
                using (var entities = walkers.ToEntityArray(Allocator.Temp))
                {
                    foreach (Entity walker in entities)
                        if (!ReviewRoute(walker, ref changed)) pendingWalkers.Add(walker);
                }
                Mod.Log.Info($"Graph applied: {reviewLanes.Count} crossing lanes; {changed} walking routes requested again.");
                scanWalkers = false;
            }
            else
            {
                finished.Clear();
                foreach (Entity walker in pendingWalkers)
                    if (!Live(walker) || !walkers.MatchesIgnoreFilter(walker) || ReviewRoute(walker, ref changed))
                        finished.Add(walker);
                foreach (Entity walker in finished) pendingWalkers.Remove(walker);
            }
            if (pendingWalkers.Count == 0) reviewLanes.Clear();
        }

        private bool ReviewRoute(Entity walker, ref int changed)
        {
            var path = EntityManager.GetComponentData<PathOwner>(walker);
            if ((path.m_State & (PathFlags.Pending | PathFlags.Scheduled)) != 0) return false;
            if ((path.m_State & (PathFlags.Obsolete | PathFlags.Failed)) != 0) return true;
            var current = EntityManager.GetComponentData<HumanCurrentLane>(walker).m_Lane;
            var elements = EntityManager.GetBuffer<PathElement>(walker, true);
            for (int i = math.max(0, path.m_ElementIndex); i < elements.Length; i++)
            {
                Entity lane = elements[i].m_Target;
                if (lane == current || !reviewLanes.Contains(lane)) continue;
                path.m_State |= PathFlags.Obsolete;
                EntityManager.SetComponentData(walker, path);
                changed++;
                break;
            }
            return true;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            waitingForGraph.Clear();
            reviewLanes.Clear();
            pendingWalkers.Clear();
            scanWalkers = false;
            RefreshSavedRules();
        }

        internal void RefreshSavedRules()
        {
            var matches = new List<Entity>();
            using (var roads = GetRestrictedRoads())
            {
                foreach (Entity road in roads)
                {
                    if (!IsRoad(road)) continue;
                    foreach (RoadPart part in Target.AllParts)
                    {
                        var target = new Target(road, part);
                        if (!Blocked(target)) continue;
                        Collect(target, matches);
                        Refresh(matches, true);
                    }
                }
            }
        }

        internal bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e)
            && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);

        internal bool IsRoad(Entity e) => Live(e) && EntityManager.HasComponent<Road>(e)
            && EntityManager.HasComponent<Edge>(e) && EntityManager.HasComponent<Curve>(e);

        internal bool Blocked(Target target) => target.Valid
            && EntityManager.HasComponent<CrossingRestriction>(target.Road)
            && (EntityManager.GetComponentData<CrossingRestriction>(target.Road).Parts & target.Part) != 0;

        internal bool CrossingLane(Entity e)
        {
            if (!Live(e) || !EntityManager.HasComponent<PedestrianLane>(e)
                || !EntityManager.HasComponent<Owner>(e) || !EntityManager.HasComponent<Curve>(e))
                return false;
            var flags = EntityManager.GetComponentData<PedestrianLane>(e).m_Flags;
            return (flags & (PedestrianLaneFlags.Crosswalk | PedestrianLaneFlags.Unsafe)) != 0;
        }

        // Each crossing at a node belongs to the approach it cuts across. The offset from
        // the node separates opposite arms; crossing direction separates oblique arms.
        // Central geometry or a tied score has no unique approach.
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

        internal Target TargetOf(Entity lane)
        {
            if (!CrossingLane(lane)) return default;
            Entity owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            var curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
            var flags = EntityManager.GetComponentData<PedestrianLane>(lane).m_Flags;
            bool markedAsCrossing = (flags & PedestrianLaneFlags.Crosswalk) != 0;
            if (!markedAsCrossing && (flags & PedestrianLaneFlags.SideConnection) != 0) return default;
            if (IsRoad(owner))
            {
                if (!markedAsCrossing && !CrossesRoad(curve, EntityManager.GetComponentData<Curve>(owner).m_Bezier))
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
                if (!markedAsCrossing && !CrossesRoad(curve, roadCurve)) continue;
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

        // Unsafe also occurs on links that are not road crossings. Only accept an
        // unlabelled unsafe link when its endpoints straddle the local road centreline.
        private static bool CrossesRoad(Bezier4x3 link, Bezier4x3 road)
        {
            float3 mid = MathUtils.Position(link, 0.5f);
            float best = float.MaxValue;
            float3 closest = default;
            float2 normal = default;
            float3 a = road.a;
            for (int i = 1; i <= 16; i++)
            {
                float3 b = MathUtils.Position(road, i / 16f);
                float2 d = b.xz - a.xz;
                float t = math.saturate(math.dot(mid.xz - a.xz, d) / math.max(math.lengthsq(d), 0.0001f));
                float3 p = math.lerp(a, b, t);
                float distance = math.distancesq(mid, p);
                if (distance < best)
                {
                    best = distance;
                    closest = p;
                    normal = math.normalizesafe(new float2(-d.y, d.x));
                }
                a = b;
            }
            float left = math.dot(link.a.xz - closest.xz, normal);
            float right = math.dot(link.d.xz - closest.xz, normal);
            return math.abs(mid.y - closest.y) < 2.5f && left * right < 0f
                && math.min(math.abs(left), math.abs(right)) > 0.5f;
        }

        internal void Collect(Target target, List<Entity> lanes)
        {
            lanes.Clear();
            if (!target.Valid) return;
            Entity owner = target.Owner(EntityManager);
            if (!EntityManager.HasBuffer<SubLane>(owner)) return;
            var buffer = EntityManager.GetBuffer<SubLane>(owner, true);
            for (int i = 0; i < buffer.Length; i++)
            {
                Entity lane = buffer[i].m_SubLane;
                if (target.Matches(TargetOf(lane))) lanes.Add(lane);
            }
        }

        internal void SetBlocked(Target target, bool blocked, List<Entity> lanes)
        {
            if (!target.Valid || !IsRoad(target.Road) || blocked == Blocked(target)) return;
            var em = EntityManager;
            bool existed = em.HasComponent<CrossingRestriction>(target.Road);
            var rule = existed ? em.GetComponentData<CrossingRestriction>(target.Road) : default;
            rule.Parts = blocked ? rule.Parts | target.Part : rule.Parts & ~target.Part;
            if (rule.Parts == RoadPart.None) em.RemoveComponent<CrossingRestriction>(target.Road);
            else if (existed) em.SetComponentData(target.Road, rule);
            else em.AddComponentData(target.Road, rule);
            Refresh(lanes, blocked);
            Mod.Log.Info($"Rule {target.Road} {target.Part}: blocked={blocked}, crossing lanes={lanes.Count}.");
        }

        private void Refresh(List<Entity> lanes, bool blocked)
        {
            foreach (Entity lane in lanes)
            {
                if (blocked) waitingForGraph.Add(lane);
                else
                {
                    waitingForGraph.Remove(lane);
                    reviewLanes.Remove(lane);
                }
                if (Live(lane) && !EntityManager.HasComponent<PathfindUpdated>(lane))
                    EntityManager.AddComponent<PathfindUpdated>(lane);
            }
        }
    }
}
