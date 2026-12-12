using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using PrefabBase = Game.Prefabs.PrefabBase;
using Game.Rendering;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using Color = UnityEngine.Color;

namespace BakaDontJaywalk
{
    public partial class CrossingTool : ToolBaseSystem
    {
        internal enum Operation { Inspect, Block, Allow, RestoreRoad }
        internal Operation Mode;
        internal RoadPart HoverPart { get; private set; }
        internal bool HoverBlocked { get; private set; }
        internal int HoverConnections { get; private set; }
        private readonly List<Entity> lanes = new List<Entity>();
        private Crossings rules;
        private OverlayRenderSystem overlays;

        public override string toolID => "BakaDontJaywalk";
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        protected override void OnCreate()
        {
            base.OnCreate();
            rules = World.GetOrCreateSystemManaged<Crossings>();
            overlays = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            applyAction.shouldBeEnabled = true;
            secondaryApplyAction.shouldBeEnabled = true;
            Mode = Operation.Inspect;
        }

        protected override void OnStopRunning()
        {
            applyAction.shouldBeEnabled = false;
            secondaryApplyAction.shouldBeEnabled = false;
            HoverPart = RoadPart.None;
            HoverBlocked = false;
            HoverConnections = 0;
            base.OnStopRunning();
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.typeMask = TypeMask.Net;
            m_ToolRaycastSystem.netLayerMask = Layer.Road | Layer.PublicTransportRoad;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }

        internal void ExitTool() => m_ToolSystem.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                ExitTool();
                return inputDeps;
            }
            var target = GetRaycastResult(out Entity hit, out RaycastHit info) && rules.Live(hit)
                ? Pick(hit, info.m_HitPosition) : default;
            bool segment = target.Valid && target.Part == RoadPart.Interior;
            bool restore = Mode == Operation.RestoreRoad;
            bool actionable = target.Valid && (!restore || segment);
            if (target.Valid && secondaryApplyAction.WasPressedThisFrame())
            {
                if (rules.Blocked(target)) Apply(target, false);
            }
            else if (actionable && applyAction.WasPressedThisFrame())
            {
                if (restore)
                {
                    foreach (RoadPart part in Target.AllParts)
                        Apply(new Target(target.Road, part), false);
                }
                else if (Mode == Operation.Block || Mode == Operation.Allow)
                    Apply(target, Mode == Operation.Block);
            }

            HoverPart = target.Part;
            HoverBlocked = target.Valid && rules.Blocked(target);
            HoverConnections = 0;
            if (!target.Valid && !rules.HasRules) return inputDeps;
            var overlay = overlays.GetBuffer(out JobHandle writers);
            writers.Complete();
            DrawBlocked(overlay);
            if (!target.Valid) return inputDeps;
            rules.Collect(target, lanes);
            HoverConnections = lanes.Count;
            if (!actionable) return inputDeps;

            var hover = new Color(0.2f, 0.9f, 1f);
            if (restore)
            {
                foreach (RoadPart part in Target.AllParts)
                    DrawTarget(overlay, new Target(target.Road, part), hover, 0.6f);
            }
            else
            {
                DrawTarget(overlay, target, hover, HoverBlocked ? 0.85f : 1.2f);
            }
            return inputDeps;
        }

        private void Apply(Target target, bool blocked)
        {
            rules.Collect(target, lanes);
            rules.SetBlocked(target, blocked, lanes);
        }

        private void DrawBlocked(OverlayRenderSystem.Buffer overlay)
        {
            if (!rules.HasRules) return;
            var red = new Color(1f, 0.24f, 0.16f);
            using (var roads = rules.GetRestrictedRoads())
            {
                foreach (Entity road in roads)
                {
                    if (!rules.IsRoad(road)) continue;
                    var parts = EntityManager.GetComponentData<CrossingRestriction>(road).Parts;
                    foreach (RoadPart part in Target.AllParts)
                        if ((parts & part) != 0)
                            DrawTarget(overlay, new Target(road, part), red, 1.6f);
                }
            }
        }

        private void DrawTarget(OverlayRenderSystem.Buffer overlay, Target target, Color color, float width)
        {
            var road = EntityManager.GetComponentData<Curve>(target.Road).m_Bezier;
            if (target.Part == RoadPart.Interior)
            {
                DrawDots(overlay, road, color, width);
                return;
            }
            rules.Collect(target, lanes);
            foreach (var lane in lanes)
                DrawDots(overlay, EntityManager.GetComponentData<Curve>(lane).m_Bezier, color, width);
            // A saved end rule may temporarily have no lanes after a road upgrade.
            if (lanes.Count == 0)
                overlay.DrawCircle(color, target.Part == RoadPart.Start ? road.a : road.d, 2f * width);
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

        private Target Pick(Entity hit, float3 position)
        {
            var direct = rules.TargetOf(hit);
            if (direct.Valid) return direct;
            if (EntityManager.HasComponent<Owner>(hit) && !EntityManager.HasComponent<Edge>(hit)
                && !EntityManager.HasComponent<Node>(hit))
                hit = EntityManager.GetComponentData<Owner>(hit).m_Owner;
            bool road = rules.IsRoad(hit);

            var nearest = new NearbyCrossings();
            if (road)
            {
                var edge = EntityManager.GetComponentData<Edge>(hit);
                FindClosest(edge.m_Start, position, ref nearest);
                FindClosest(edge.m_End, position, ref nearest);
            }
            else if (rules.Live(hit) && EntityManager.HasComponent<Node>(hit))
                FindClosest(hit, position, ref nearest);
            if (nearest.First.Valid)
                return nearest.Ambiguous ? default : nearest.First;
            return road ? new Target(hit, RoadPart.Interior) : default;
        }

        // Distances refer to distinct arms, so the two halves of one crossing count once.
        private struct NearbyCrossings
        {
            internal Target First;
            internal float Distance;
            private float secondDistance;
            internal bool Ambiguous => secondDistance - Distance < 0.25f;

            internal void Consider(Target target, float distanceSquared)
            {
                if (distanceSquared > 36f) return;
                float distance = math.sqrt(distanceSquared);
                if (!First.Valid)
                {
                    First = target;
                    Distance = distance;
                    secondDistance = float.PositiveInfinity;
                }
                else if (target.Matches(First))
                    Distance = math.min(distance, Distance);
                else if (distance < Distance)
                {
                    secondDistance = Distance;
                    First = target;
                    Distance = distance;
                }
                else secondDistance = math.min(secondDistance, distance);
            }
        }

        private void FindClosest(Entity node, float3 point, ref NearbyCrossings nearest)
        {
            if (!rules.Live(node) || !EntityManager.HasBuffer<SubLane>(node)) return;
            var list = EntityManager.GetBuffer<SubLane>(node, true);
            for (int i = 0; i < list.Length; i++)
            {
                var lane = list[i].m_SubLane;
                Target target = rules.TargetOf(lane);
                if (!target.Valid) continue;
                float distanceSquared = float.PositiveInfinity;
                var curve = EntityManager.GetComponentData<Curve>(lane).m_Bezier;
                float3 a = curve.a;
                for (int j = 1; j <= 8; j++)
                {
                    float3 b = MathUtils.Position(curve, j / 8f);
                    float3 delta = b - a;
                    float t = math.saturate(math.dot(point - a, delta) / math.max(0.0001f, math.lengthsq(delta)));
                    float distance = math.distancesq(point, a + t * delta);
                    distanceSquared = math.min(distanceSquared, distance);
                    a = b;
                }
                nearest.Consider(target, distanceSquared);
            }
        }
    }
}
