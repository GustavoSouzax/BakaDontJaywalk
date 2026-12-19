using System;
using System.Collections.Generic;
using Game.Common;
using Game.Pathfind;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace BakaDontJaywalk
{
    public partial class Crossings
    {
        private readonly HashSet<Entity> indexed = new HashSet<Entity>();
        private readonly HashSet<Entity> rebuilt = new HashSet<Entity>();
        private readonly HashSet<Entity> refreshLater = new HashSet<Entity>();
        private NativeParallelHashSet<Entity> snapshot;
        private JobHandle readers, retired;
        private readonly List<Batch> batches = new List<Batch>();

        private sealed class Batch
        {
            internal PathfindQueueSystem Queue;
            internal bool Creation, Scheduled;
            internal JobHandle Filter, Writers;
            internal NativeList<Entity> Hits;
            internal HashSet<Entity> Superseded;
        }

        // Do not let a result from before an undo/re-block count as the new closure.
        private void ForgetClosure(Entity lane)
        {
            filtered.Remove(lane);
            CancelReview(lane);
            foreach (var batch in batches)
                (batch.Superseded ??= new HashSet<Entity>()).Add(lane);
        }

        internal bool TryGetBlocked(out NativeParallelHashSet<Entity> blocked)
        {
            blocked = default;
            if (!HasRules) return false;
            if (dirty) RebuildIndex();
            if (indexed.Count == 0) return false;
            if (!snapshot.IsCreated)
            {
                snapshot = new NativeParallelHashSet<Entity>(indexed.Count, Allocator.Persistent);
                foreach (var lane in indexed) snapshot.Add(lane);
            }
            blocked = snapshot;
            return true;
        }

        private void RebuildIndex()
        {
            dirty = false;
            rebuilt.Clear();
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
                        foreach (var lane in affected) rebuilt.Add(lane);
                    }
                }
            }
            if (indexed.SetEquals(rebuilt)) return;
            revision++;
            foreach (var old in indexed)
            {
                if (rebuilt.Contains(old)) continue;
                ForgetClosure(old);
                RequestRefresh(old);
            }
            foreach (var lane in rebuilt)
                if (!indexed.Contains(lane)) RequestRefresh(lane);
            indexed.Clear();
            indexed.UnionWith(rebuilt);
            // Old readers retain an immutable snapshot until their own jobs finish.
            if (snapshot.IsCreated)
            {
                retired = JobHandle.CombineDependencies(retired, snapshot.Dispose(readers));
                readers = default;
                snapshot = default;
            }
        }

        private void RequestRefresh(Entity lane)
        {
            // Never perform structural changes inside the Enqueue prefix.
            if (Live(lane) && !EntityManager.HasComponent<PathfindUpdated>(lane) &&
                !EntityManager.HasComponent<Created>(lane) && !EntityManager.HasComponent<Updated>(lane))
                refreshLater.Add(lane);
        }

        internal void TrackBatch(PathfindQueueSystem queue, bool creation, JobHandle job, NativeList<Entity> hits)
        {
            readers = JobHandle.CombineDependencies(readers, job);
            batches.Add(new Batch { Queue = queue, Creation = creation, Filter = job, Hits = hits });
        }

        // Pending holds the filter dependency. Once scheduled, the game replaces it
        // with the combined graph writers. Already retired actions need no fence.
        private static bool TryGetWriters<T>(PathfindQueueSystem.ActionList<T> actions,
            JobHandle filter, out JobHandle writers) where T : struct, IDisposable
        {
            writers = default;
            foreach (var item in actions.m_Items)
            {
                if ((item.m_Flags & PathFlags.Pending) != 0 && item.m_Dependencies.Equals(filter)) return false;
                if ((item.m_Flags & PathFlags.Scheduled) != 0)
                    writers = JobHandle.CombineDependencies(writers, item.m_Dependencies);
            }
            return true;
        }

        private void DrainFilters()
        {
            foreach (var lane in refreshLater) RefreshLane(lane);
            refreshLater.Clear();
            if (retired.IsCompleted) retired.Complete();
            int closures = 0;
            for (int i = batches.Count - 1; i >= 0; i--)
            {
                var batch = batches[i];
                if (!batch.Scheduled)
                {
                    if (!batch.Filter.IsCompleted) continue;
                    bool ready = batch.Creation
                        ? TryGetWriters(batch.Queue.GetCreateActions(), batch.Filter, out batch.Writers)
                        : TryGetWriters(batch.Queue.GetUpdateActions(), batch.Filter, out batch.Writers);
                    if (!ready) continue;
                    batch.Filter.Complete();
                    batch.Scheduled = true;
                }
                if (batch.Hits.Length != 0 && !batch.Writers.IsCompleted) continue;
                if (batch.Hits.Length != 0) batch.Writers.Complete();
                foreach (var lane in batch.Hits)
                {
                    if (batch.Superseded?.Contains(lane) == true || !indexed.Contains(lane) ||
                        !Live(lane) || !filtered.Add(lane)) continue;
                    QueueReview(lane);
                    closures++;
                }
                batch.Hits.Dispose();
                batches.RemoveAt(i);
            }
            if (batches.Count == 0) readers = default;
            if (closures > 0) Mod.Log.Info($"Filtered {closures} crossing lanes. Route review queued.");
        }

        private void ResetFilters()
        {
            foreach (var batch in batches)
            {
                batch.Filter.Complete();
                batch.Hits.Dispose();
            }
            batches.Clear();
            readers.Complete();
            retired.Complete();
            if (snapshot.IsCreated) snapshot.Dispose();
            snapshot = default;
            indexed.Clear();
            rebuilt.Clear();
            refreshLater.Clear();
            filtered.Clear();
        }
    }
}
