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
using Game.Input;
using Color = UnityEngine.Color;

namespace BakaDontJaywalk
{
    public partial class CrossingTool : ToolBaseSystem
    {
        private const float SelectionRadius = 6f;
        private const float AmbiguityTolerance = 0.25f;
        private const float NodeRadius = 20f;
        internal enum Operation { Inspect, Block, Allow, RestoreRoad, BlockIntersection }
        internal Operation Mode { get; private set; }
        internal int HoverPart { get; private set; }
        internal bool HoverBlocked { get; private set; }
        internal int HoverConnections { get; private set; }
        internal int HoverFiltered { get; private set; }
        internal bool Continuous { get; private set; }
        internal int Feedback => UnityEngine.Time.unscaledTime < feedbackUntil ? feedback : 0;
        private float feedbackUntil;
        private int feedback;
        private bool dragging, requestUndo, requestClear;
        private Target previous;
        private readonly List<Entity> lanes = new List<Entity>();
        private readonly List<Target> arms = new List<Target>();
        private Crossings rules;
        private OverlayRenderSystem overlays;
        private CameraUpdateSystem cameras;

        public override string toolID => "BakaDontJaywalk";
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        protected override void OnCreate()
        {
            base.OnCreate();
            rules = World.GetOrCreateSystemManaged<Crossings>();
            overlays = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
        }

        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            applyAction.shouldBeEnabled = secondaryApplyAction.shouldBeEnabled = true;
            Mod.Settings?.SetUndoEnabled(true);
            Mode = Operation.Inspect;
            cacheRevision = -1;
            feedback = 0;
        }

        protected override void OnStopRunning()
        {
            FinishStroke();
            applyAction.shouldBeEnabled = secondaryApplyAction.shouldBeEnabled = false;
            Mod.Settings?.SetUndoEnabled(false);
            requestUndo = requestClear = false;
            HoverPart = HoverConnections = HoverFiltered = 0;
            HoverBlocked = false;
            markers.Clear();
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
        internal void Undo() => requestUndo = true;
        internal void ClearAll() => requestClear = true;

        internal void SetMode(Operation mode)
        {
            FinishStroke();
            Mode = mode;
            feedback = 0;
        }

        internal void SetContinuous(bool value)
        {
            FinishStroke();
            Continuous = value;
        }

        private void Notify(int message)
        {
            feedback = message;
            feedbackUntil = UnityEngine.Time.unscaledTime + 2.5f;
        }

        private void FinishStroke()
        {
            if (dragging) rules.EndEdit();
            dragging = false;
            previous = default;
        }

        private bool ProcessCommands()
        {
            bool undo = requestUndo || (InputManager.instance?.hasInputFieldFocus != true &&
                Mod.Settings?.UndoAction?.WasPressedThisFrame() == true);
            if (!undo && !requestClear) return false;
            FinishStroke();
            if (undo)
            {
                if (rules.Undo()) Notify(1);
            }
            else if (rules.HasRules)
            {
                rules.ClearAll();
                Notify(2);
            }
            requestUndo = requestClear = false;
            return true;
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                ExitTool();
                return inputDeps;
            }
            if (dragging && (!applyAction.IsPressed() || applyAction.WasReleasedThisFrame())) FinishStroke();
            bool command = ProcessCommands();
            bool hitMap = GetRaycastResult(out Entity hit, out RaycastHit info) && rules.Live(hit);
            var target = hitMap ? Pick(hit, info.m_HitPosition) : default;
            bool group = Mode == Operation.BlockIntersection;
            arms.Clear();
            if (group && hitMap) FindArms(hit, info.m_HitPosition, target);
            if (!command) HandleClick(target, group);

            HoverPart = HoverConnections = HoverFiltered = 0;
            HoverBlocked = false;
            if (group && arms.Count > 0)
            {
                HoverPart = 8; // Panel-only aggregate, never saved as a RoadPart.
                HoverBlocked = true;
                foreach (var arm in arms)
                {
                    HoverBlocked &= rules.Blocked(arm);
                    Count(arm);
                }
            }
            else if (!group && target.Valid)
            {
                HoverPart = (int)target.Part;
                HoverBlocked = rules.Blocked(target);
                Count(target);
            }
            if (HoverPart == 0 && !rules.HasRules) return inputDeps;

            var overlay = overlays.GetBuffer(out JobHandle writers);
            writers.Complete();
            DrawBlocked(overlay);
            var hover = new Color(0.2f, 0.9f, 1f);
            if (group)
            {
                foreach (var arm in arms) DrawTarget(overlay, arm, hover, 0.85f);
            }
            else if (target.Valid && Mode == Operation.RestoreRoad)
            {
                foreach (RoadPart part in Target.AllParts)
                    DrawTarget(overlay, new Target(target.Road, part), hover, 0.6f);
            }
            else if (target.Valid) DrawTarget(overlay, target, hover, HoverBlocked ? 0.85f : 1.2f);
            return inputDeps;
        }

        private void Count(Target target)
        {
            rules.Collect(target, lanes);
            HoverConnections += lanes.Count;
            HoverFiltered += rules.CountFiltered(lanes);
        }

        private void HandleClick(Target target, bool group)
        {
            if (secondaryApplyAction.WasPressedThisFrame())
            {
                FinishStroke();
                if (target.Valid && (!group || arms.Contains(target)) && rules.Blocked(target))
                {
                    rules.BeginEdit();
                    rules.SetBlocked(target, false);
                    rules.EndEdit();
                    feedback = 0;
                }
                return;
            }
            bool pressed = applyAction.WasPressedThisFrame();
            if (group)
            {
                if (!pressed) return;
                if (arms.Count == 0) { Notify(3); return; }
                rules.BeginEdit();
                foreach (var arm in arms) rules.SetBlocked(arm, true);
                rules.EndEdit();
                Notify(4);
                return;
            }
            if (!target.Valid || Mode == Operation.Inspect) return;
            if (Mode == Operation.RestoreRoad)
            {
                if (!pressed) return;
                rules.BeginEdit();
                foreach (RoadPart part in Target.AllParts) rules.SetBlocked(new Target(target.Road, part), false);
                rules.EndEdit();
                feedback = 0;
                return;
            }
            if (pressed)
            {
                FinishStroke();
                rules.BeginEdit();
                dragging = Continuous && applyAction.IsPressed();
            }
            else if (!dragging || previous.Matches(target)) return;
            rules.SetBlocked(target, Mode == Operation.Block);
            feedback = 0;
            previous = target;
            if (!dragging) rules.EndEdit();
        }

        private void FindArms(Entity hit, float3 point, Target target)
        {
            Entity node = Entity.Null;
            if (target.Valid && target.Part != RoadPart.Interior) node = target.Owner(EntityManager);
            else if (EntityManager.HasComponent<Node>(hit)) node = hit;
            else if (target.Valid)
            {
                var edge = EntityManager.GetComponentData<Edge>(target.Road);
                float start = DistanceToNode(edge.m_Start, point), end = DistanceToNode(edge.m_End, point);
                if (math.min(start, end) > NodeRadius || math.abs(start - end) < AmbiguityTolerance) return;
                node = start < end ? edge.m_Start : edge.m_End;
            }
            if (!rules.Live(node) || !EntityManager.HasBuffer<SubLane>(node)) return;
            var list = EntityManager.GetBuffer<SubLane>(node, true);
            for (int i = 0; i < list.Length; i++)
            {
                var arm = rules.TargetOf(list[i].m_SubLane);
                if (arm.Valid && arm.Part != RoadPart.Interior && arm.Owner(EntityManager) == node &&
                    !arms.Contains(arm)) arms.Add(arm);
            }
        }

        private float DistanceToNode(Entity node, float3 point) =>
            rules.Live(node) && EntityManager.HasComponent<Node>(node)
                ? math.distance(point, EntityManager.GetComponentData<Node>(node).m_Position)
                : float.PositiveInfinity;

        private Target Pick(Entity hit, float3 position)
        {
            var direct = rules.TargetOf(hit);
            if (direct.Valid && Mode != Operation.RestoreRoad) return direct;
            if (EntityManager.HasComponent<Owner>(hit) && !EntityManager.HasComponent<Edge>(hit)
                && !EntityManager.HasComponent<Node>(hit))
                hit = EntityManager.GetComponentData<Owner>(hit).m_Owner;
            bool road = rules.IsRoad(hit);
            // In restore mode the road wins even if both crosswalks are within reach.
            if (Mode == Operation.RestoreRoad)
                return road ? new Target(hit, RoadPart.Interior) : default;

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
            internal bool Ambiguous => secondDistance - Distance < AmbiguityTolerance;

            internal void Consider(Target target, float distanceSquared)
            {
                if (distanceSquared > SelectionRadius * SelectionRadius) return;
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
