using Game.Pathfind;
using HarmonyLib;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace BakaDontJaywalk
{
    internal static class RouteFilter
    {
        // Keep a pedestrian-only edge addressable for the next update. A zero
        // method mask would make CreateEdgesJob skip creating it altogether.
        internal static void CloseWalking(ref PathSpecification spec)
        {
            if ((spec.m_Methods & PathMethod.Pedestrian) == 0) return;
            if (spec.m_Methods == PathMethod.Pedestrian)
                spec.m_Flags &= ~(EdgeFlags.Forward | EdgeFlags.Backward | EdgeFlags.AllowMiddle
                    | EdgeFlags.FreeForward | EdgeFlags.FreeBackward | EdgeFlags.AllowEnter | EdgeFlags.AllowExit);
            else
                spec.m_Methods &= ~PathMethod.Pedestrian;
        }

        private static bool Filter(Entity owner, in NativeParallelHashSet<Entity> blocked,
            ref PathSpecification primary, ref PathSpecification secondary)
        {
            if (((primary.m_Methods | secondary.m_Methods) & PathMethod.Pedestrian) == 0 ||
                !blocked.Contains(owner)) return false;
            CloseWalking(ref primary);
            CloseWalking(ref secondary);
            return true;
        }

        // Only the queue owns the action arrays. Chain the filter to the producer
        // and hand the new dependency to the game instead of waiting on the main thread.
        private struct FilterCreates : IJob
        {
            [ReadOnly] public NativeParallelHashSet<Entity> Blocked;
            public NativeArray<CreateActionData> Batch;
            public NativeList<Entity> Hits;
            public void Execute()
            {
                for (int i = 0; i < Batch.Length; i++)
                {
                    var edge = Batch[i];
                    if (!Filter(edge.m_Owner, Blocked, ref edge.m_Specification, ref edge.m_SecondarySpecification)) continue;
                    Batch[i] = edge;
                    Hits.Add(edge.m_Owner);
                }
            }
        }

        private struct FilterUpdates : IJob
        {
            [ReadOnly] public NativeParallelHashSet<Entity> Blocked;
            public NativeArray<UpdateActionData> Batch;
            public NativeList<Entity> Hits;
            public void Execute()
            {
                for (int i = 0; i < Batch.Length; i++)
                {
                    var edge = Batch[i];
                    if (!Filter(edge.m_Owner, Blocked, ref edge.m_Specification, ref edge.m_SecondarySpecification)) continue;
                    Batch[i] = edge;
                    Hits.Add(edge.m_Owner);
                }
            }
        }

        [HarmonyPatch(typeof(PathfindQueueSystem), nameof(PathfindQueueSystem.Enqueue),
            new[] { typeof(CreateAction), typeof(JobHandle) })]
        internal static class OnCreateEdges
        {
            [HarmonyPrefix]
            internal static void Prefix(PathfindQueueSystem __instance, CreateAction __0, ref JobHandle __1)
            {
                var rules = __instance.World.GetExistingSystemManaged<Crossings>();
                if (rules == null || __0.m_CreateData.Length == 0 || !rules.TryGetBlocked(out var blocked)) return;
                var hits = new NativeList<Entity>(Allocator.Persistent);
                try
                {
                    __1 = new FilterCreates { Blocked = blocked, Batch = __0.m_CreateData, Hits = hits }.Schedule(__1);
                }
                catch { hits.Dispose(); throw; }
                rules.TrackBatch(__instance, true, __1, hits);
            }
        }

        [HarmonyPatch(typeof(PathfindQueueSystem), nameof(PathfindQueueSystem.Enqueue),
            new[] { typeof(UpdateAction), typeof(JobHandle) })]
        internal static class OnUpdateEdges
        {
            [HarmonyPrefix]
            internal static void Prefix(PathfindQueueSystem __instance, UpdateAction __0, ref JobHandle __1)
            {
                var rules = __instance.World.GetExistingSystemManaged<Crossings>();
                if (rules == null || __0.m_UpdateData.Length == 0 || !rules.TryGetBlocked(out var blocked)) return;
                var hits = new NativeList<Entity>(Allocator.Persistent);
                try
                {
                    __1 = new FilterUpdates { Blocked = blocked, Batch = __0.m_UpdateData, Hits = hits }.Schedule(__1);
                }
                catch { hits.Dispose(); throw; }
                rules.TrackBatch(__instance, false, __1, hits);
            }
        }
    }
}
