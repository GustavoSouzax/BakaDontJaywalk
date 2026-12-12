using Game.Pathfind;
using HarmonyLib;
using Unity.Jobs;

namespace BakaDontJaywalk
{
    // Amend only graph writes for this world, after the jobs producing the batch
    // have finished. The queue retains ownership of both native arrays.
    internal static class RouteFilter
    {
        // CreateEdgesJob skips a specification with no methods. Keep the identity of
        // pedestrian-only edges so the game can reconnect them on a later update.
        internal static void CloseWalking(ref PathSpecification spec)
        {
            if ((spec.m_Methods & PathMethod.Pedestrian) == 0) return;
            if (spec.m_Methods == PathMethod.Pedestrian)
                spec.m_Flags &= ~(EdgeFlags.Forward | EdgeFlags.Backward | EdgeFlags.AllowMiddle
                    | EdgeFlags.FreeForward | EdgeFlags.FreeBackward | EdgeFlags.AllowEnter | EdgeFlags.AllowExit);
            else
                spec.m_Methods &= ~PathMethod.Pedestrian;
        }

        [HarmonyPatch(typeof(PathfindQueueSystem), nameof(PathfindQueueSystem.Enqueue),
            new[] { typeof(CreateAction), typeof(JobHandle) })]
        internal static class OnCreateEdges
        {
            [HarmonyPrefix]
            internal static void Prefix(PathfindQueueSystem __instance, CreateAction __0, JobHandle __1)
            {
                var rules = __instance.World.GetExistingSystemManaged<Crossings>();
                if (rules == null || !rules.HasRules) return;
                __1.Complete();
                var batch = __0.m_CreateData;
                for (int i = 0; i < batch.Length; i++)
                {
                    var edge = batch[i];
                    if (((edge.m_Specification.m_Methods | edge.m_SecondarySpecification.m_Methods)
                         & PathMethod.Pedestrian) == 0 || !rules.BlocksLane(edge.m_Owner)) continue;
                    CloseWalking(ref edge.m_Specification);
                    CloseWalking(ref edge.m_SecondarySpecification);
                    rules.GraphClosed(edge.m_Owner);
                    batch[i] = edge;
                }
            }
        }

        [HarmonyPatch(typeof(PathfindQueueSystem), nameof(PathfindQueueSystem.Enqueue),
            new[] { typeof(UpdateAction), typeof(JobHandle) })]
        internal static class OnUpdateEdges
        {
            [HarmonyPrefix]
            internal static void Prefix(PathfindQueueSystem __instance, UpdateAction __0, JobHandle __1)
            {
                var rules = __instance.World.GetExistingSystemManaged<Crossings>();
                if (rules == null || !rules.HasRules) return;
                __1.Complete();
                var batch = __0.m_UpdateData;
                for (int i = 0; i < batch.Length; i++)
                {
                    var edge = batch[i];
                    if (((edge.m_Specification.m_Methods | edge.m_SecondarySpecification.m_Methods)
                         & PathMethod.Pedestrian) == 0 || !rules.BlocksLane(edge.m_Owner)) continue;
                    CloseWalking(ref edge.m_Specification);
                    CloseWalking(ref edge.m_SecondarySpecification);
                    rules.GraphClosed(edge.m_Owner);
                    batch[i] = edge;
                }
            }
        }
    }
}
