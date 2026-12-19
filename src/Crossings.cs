using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Edge = Game.Net.Edge;

namespace BakaDontJaywalk
{
    // Invalidate once per modification pass, before the queue receives its
    // create and update batches. A render frame may contain several such passes.
    public partial class CrossingNetwork : GameSystemBase
    {
        private Crossings rules;
        protected override void OnCreate()
        {
            base.OnCreate();
            rules = World.GetOrCreateSystemManaged<Crossings>();
        }
        protected override void OnUpdate() => rules.NetworkChanged();
    }

    public partial class Crossings : GameSystemBase
    {
        private EntityQuery restrictedRoads, changedNetwork;
        private readonly List<Entity> affected = new List<Entity>();
        private readonly HashSet<Entity> filtered = new HashSet<Entity>();
        private readonly RuleHistory history = new RuleHistory();
        private bool dirty = true;
        private int revision;
        internal int Revision => revision;
        internal bool HasRules => !restrictedRoads.IsEmptyIgnoreFilter;
        internal bool CanUndo => history.CanUndo;

        protected override void OnCreate()
        {
            base.OnCreate();
            restrictedRoads = GetEntityQuery(ComponentType.ReadOnly<CrossingRestriction>(),
                ComponentType.ReadOnly<Road>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            changedNetwork = GetEntityQuery(Changes<Road>(), Changes<Node>(), Changes<PedestrianLane>());
            CreateReview();
        }

        private static EntityQueryDesc Changes<T>() where T : unmanaged, IComponentData =>
            new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<T>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(),
                              ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() }
            };

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            ResetFilters();
            ResetReview();
            history.Clear();
            filtered.Clear();
            Invalidate();
            RefreshSavedRules();
        }

        protected override void OnDestroy()
        {
            ResetFilters();
            ResetReview();
            base.OnDestroy();
        }

        internal void NetworkChanged()
        {
            if (HasRules ? !changedNetwork.IsEmptyIgnoreFilter : indexed.Count != 0) Invalidate();
        }

        protected override void OnUpdate()
        {
            if (dirty) RebuildIndex();
            DrainFilters();
            UpdateReview();
        }

        // The component belongs to the road, never to a transient lane.
        internal NativeArray<Entity> GetRestrictedRoads() => restrictedRoads.ToEntityArray(Allocator.Temp);
        internal bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e)
            && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);
        internal bool IsRoad(Entity e) => Live(e) && EntityManager.HasComponent<Road>(e)
            && EntityManager.HasComponent<Edge>(e) && EntityManager.HasComponent<Curve>(e);

        private RoadPart Parts(Entity road) => EntityManager.HasComponent<CrossingRestriction>(road)
            ? EntityManager.GetComponentData<CrossingRestriction>(road).Parts : RoadPart.None;
        internal bool Blocked(Target target) => target.Valid && (Parts(target.Road) & target.Part) != 0;

        internal void Collect(Target target, List<Entity> lanes)
        {
            lanes.Clear();
            if (!target.Valid || !IsRoad(target.Road)) return;
            Entity owner = target.Owner(EntityManager);
            if (!Live(owner) || !EntityManager.HasBuffer<SubLane>(owner)) return;
            var buffer = EntityManager.GetBuffer<SubLane>(owner, true);
            for (int i = 0; i < buffer.Length; i++)
            {
                Entity lane = buffer[i].m_SubLane;
                if (target.Matches(TargetOf(lane)) && !lanes.Contains(lane)) lanes.Add(lane);
            }
        }

        internal int CountFiltered(List<Entity> lanes)
        {
            int count = 0;
            foreach (Entity lane in lanes)
                if (filtered.Contains(lane)) count++;
            return count;
        }

        // A drag, an intersection or a city-wide reset is one edit.
        internal void BeginEdit() => history.Begin();
        internal void EndEdit() => history.Commit();

        internal void SetBlocked(Target target, bool block)
        {
            if (!target.Valid || !IsRoad(target.Road)) return;
            var before = Parts(target.Road);
            var after = block ? before | target.Part : before & ~target.Part;
            if (after == before) return;
            history.Record(target.Road, before);
            WriteRule(target.Road, before, after);
        }

        private void WriteRule(Entity road, RoadPart before, RoadPart after)
        {
            var rule = new CrossingRestriction { Parts = after };
            if (after == RoadPart.None) EntityManager.RemoveComponent<CrossingRestriction>(road);
            else if (before == RoadPart.None) EntityManager.AddComponentData(road, rule);
            else EntityManager.SetComponentData(road, rule);
            Invalidate();
            foreach (RoadPart part in Target.AllParts)
            {
                if (((before ^ after) & part) == 0) continue;
                Collect(new Target(road, part), affected);
                foreach (Entity lane in affected)
                {
                    ForgetClosure(lane);
                    RefreshLane(lane);
                }
            }
        }

        internal bool Undo()
        {
            EndEdit();
            while (history.CanUndo)
            {
                bool restored = false;
                foreach (var entry in history.Pop())
                {
                    if (!IsRoad(entry.Key)) continue;
                    var current = Parts(entry.Key);
                    if (current == entry.Value) continue;
                    WriteRule(entry.Key, current, entry.Value);
                    restored = true;
                }
                if (restored) return true;
            }
            return false;
        }

        internal void ClearAll()
        {
            BeginEdit();
            using (var roads = GetRestrictedRoads())
            {
                foreach (var road in roads)
                {
                    if (!IsRoad(road)) continue;
                    var before = Parts(road);
                    if (before == RoadPart.None) continue;
                    history.Record(road, before);
                    WriteRule(road, before, RoadPart.None);
                }
            }
            EndEdit();
        }

        private void Invalidate()
        {
            dirty = true;
            revision++;
        }

        private void RefreshLane(Entity lane)
        {
            if (Live(lane) && !EntityManager.HasComponent<PathfindUpdated>(lane))
                EntityManager.AddComponent<PathfindUpdated>(lane);
        }

        private void RefreshSavedRules()
        {
            using (var roads = GetRestrictedRoads())
            {
                foreach (var road in roads)
                {
                    if (!IsRoad(road)) continue;
                    var parts = Parts(road);
                    foreach (RoadPart part in Target.AllParts)
                    {
                        if ((parts & part) == 0) continue;
                        Collect(new Target(road, part), affected);
                        foreach (var lane in affected) RefreshLane(lane);
                    }
                }
            }
        }

        // After removing Harmony, ask the base game to restore its own path edges.
        internal void ReleaseGraph()
        {
            ResetFilters();
            ResetReview();
            RefreshSavedRules();
        }
    }
}
