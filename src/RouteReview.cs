using System;
using System.Collections.Generic;
using Game.Common;
using Game.Creatures;
using Game.Pathfind;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace BakaDontJaywalk
{
    public partial class Crossings
    {
        private const int OwnersPerUpdate = 1024;
        private const int EntriesPerUpdate = 32768;
        private const int RetryInterval = 4;
        private const int RetriesPerUpdate = 128;

        private EntityQuery routeOwners;
        private readonly HashSet<Entity> queuedLanes = new HashSet<Entity>();
        private readonly HashSet<Entity> reviewLanes = new HashSet<Entity>();
        private readonly Queue<(Entity human, Entity blockedLane)> deferredRoutes = new Queue<(Entity, Entity)>();
        private readonly HashSet<Entity> deferredHumans = new HashSet<Entity>();
        private Entity[] routeSnapshot = Array.Empty<Entity>();
        private int nextOwner, ownerCount, retryTick, markedRoutes;

        private void CreateReview()
        {
            // A passenger can have a remaining walk but no HumanCurrentLane until disembarking.
            routeOwners = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Human>(), ComponentType.ReadWrite<PathOwner>(),
                    ComponentType.ReadOnly<PathElement>() },
                Any = new[] { ComponentType.ReadOnly<HumanCurrentLane>(), ComponentType.ReadOnly<CurrentVehicle>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() }
            });
        }

        private void ResetReview()
        {
            queuedLanes.Clear();
            reviewLanes.Clear();
            deferredRoutes.Clear();
            deferredHumans.Clear();
            routeSnapshot = Array.Empty<Entity>();
            nextOwner = ownerCount = retryTick = markedRoutes = 0;
        }

        private void QueueReview(Entity lane)
        {
            // A new closure during a scan needs a pass over the already visited owners too.
            if (!reviewLanes.Contains(lane)) queuedLanes.Add(lane);
        }

        private void CancelReview(Entity lane)
        {
            queuedLanes.Remove(lane);
            if (!reviewLanes.Remove(lane) || reviewLanes.Count != 0) return;
            deferredRoutes.Clear();
            deferredHumans.Clear();
            nextOwner = ownerCount = retryTick = 0;
            ReportReview();
        }

        private void StartReview()
        {
            reviewLanes.UnionWith(queuedLanes);
            queuedLanes.Clear();
            // Keep only versioned IDs between updates. Chunks and buffers may change every frame.
            using (var owners = routeOwners.ToEntityArray(Allocator.Temp))
            {
                nextOwner = 0;
                ownerCount = owners.Length;
                if (routeSnapshot.Length < ownerCount) routeSnapshot = new Entity[ownerCount];
                if (ownerCount != 0) NativeArray<Entity>.Copy(owners, routeSnapshot, ownerCount);
            }
        }

        private void UpdateReview()
        {
            if (nextOwner == ownerCount && queuedLanes.Count != 0) StartReview();
            if (reviewLanes.Count == 0) return;

            int owners = OwnersPerUpdate, entries = EntriesPerUpdate;
            if (deferredRoutes.Count != 0 && ++retryTick >= RetryInterval)
            {
                retryTick = 0;
                int retries = Math.Min(deferredRoutes.Count, RetriesPerUpdate);
                for (int i = 0; i < retries && entries > 0; i++)
                {
                    var retry = deferredRoutes.Dequeue();
                    deferredHumans.Remove(retry.human);
                    ReviewOwner(retry.human, retry.blockedLane, ref entries);
                    owners--;
                }
            }

            // Finish each individual route atomically, even if it exceeds the remaining entry budget.
            while (nextOwner < ownerCount && owners-- > 0 && entries > 0)
            {
                Entity human = routeSnapshot[nextOwner++];
                if (!deferredHumans.Contains(human)) ReviewOwner(human, Entity.Null, ref entries);
            }
            if (nextOwner != ownerCount) return;
            if (ownerCount > 0 || (deferredRoutes.Count == 0 && markedRoutes > 0)) ReportReview();
            nextOwner = ownerCount = 0;
            if (deferredRoutes.Count == 0) reviewLanes.Clear();
        }

        private void ReportReview()
        {
            Mod.Log.Info($"Route review: {markedRoutes} paths marked obsolete, {deferredRoutes.Count} deferred.");
            markedRoutes = 0;
        }

        private void DeferRoute(Entity human, Entity blockedLane)
        {
            if (deferredHumans.Add(human)) deferredRoutes.Enqueue((human, blockedLane));
        }

        private void ReviewOwner(Entity human, Entity blockedLane, ref int entries)
        {
            if (!Live(human) || !routeOwners.MatchesIgnoreFilter(human)) return;
            bool riding = EntityManager.HasComponent<CurrentVehicle>(human);
            if (riding && blockedLane != Entity.Null && reviewLanes.Contains(blockedLane))
            {
                // Only poll the passenger's presence on board. Re-read the route on exit.
                DeferRoute(human, blockedLane);
                return;
            }
            var path = EntityManager.GetComponentData<PathOwner>(human);
            if ((path.m_State & (PathFlags.Pending | PathFlags.Scheduled)) != 0)
            {
                DeferRoute(human, Entity.Null);
                return;
            }
            if ((path.m_State & (PathFlags.Obsolete | PathFlags.Failed)) != 0) return;

            var elements = EntityManager.GetBuffer<PathElement>(human, true);
            int start = Math.Max(0, path.m_ElementIndex);
            bool checkedPrefix = false;
            for (int i = start; i < elements.Length; i++)
            {
                entries--;
                Entity lane = elements[i].m_Target;
                if (!reviewLanes.Contains(lane) || !BlocksLane(lane)) continue;
                if (riding)
                {
                    DeferRoute(human, lane);
                    return;
                }
                if (!checkedPrefix)
                {
                    checkedPrefix = true;
                    // A crossing may span multiple lanes. Protect just its uninterrupted prefix.
                    var current = TargetOf(EntityManager.GetComponentData<HumanCurrentLane>(human).m_Lane);
                    while (current.Valid && start < elements.Length && current.Matches(TargetOf(elements[start].m_Target)))
                        start++;
                    if (i < start)
                    {
                        i = start - 1;
                        continue;
                    }
                }
                path.m_State |= PathFlags.Obsolete;
                EntityManager.SetComponentData(human, path);
                markedRoutes++;
                return;
            }
        }
    }
}
