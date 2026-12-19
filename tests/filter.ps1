#Requires -Version 7.2
# Exercise both real Harmony prefixes, their jobs and the batch tracker. The queue,
# job scheduler and native containers below are deterministic in-memory test doubles.
$ErrorActionPreference = 'Stop'
$files = foreach ($file in 'RouteFilter.cs', 'GraphTracking.cs') {
    Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\src\$file") -Raw
}
$imports = ($files -split '\r?\n' | Where-Object { $_ -match '^using ' } | Sort-Object -Unique) -join "`n"
$sources = ($files -replace '(?m)^using [^;]+;', '') -join "`n"
$fixture = @'
namespace HarmonyLib {
    public class HarmonyPatch : Attribute { public HarmonyPatch(Type t, string method, Type[] args) {} }
    public class HarmonyPrefix : Attribute {}
}
namespace Game.Common { public struct Created {} public struct Updated {} public struct PathfindUpdated {} }
namespace Unity.Entities {
    public readonly record struct Entity(int Id) {
        public static implicit operator Entity(int id) => new Entity(id);
    }
}
namespace Unity.Jobs {
    public interface IJob { void Execute(); }
    public readonly record struct JobHandle(Func<bool> Ready, Action Run) {
        public bool IsCompleted => Ready == null || Ready();
        public void Complete() {
            if (!IsCompleted) throw new Exception("Premature Complete on unfinished job");
        }
        public static JobHandle CombineDependencies(JobHandle a, JobHandle b) =>
            new(() => a.IsCompleted && b.IsCompleted, null);
        public static JobHandle Waiting(Action work = null) {
            bool done = false;
            return new(() => done, () => { work?.Invoke(); done = true; });
        }
    }
    public static class Scheduler {
        public static JobHandle Schedule<T>(this T job, JobHandle producer) where T : struct, IJob =>
            JobHandle.Waiting(() => { producer.Complete(); job.Execute(); });
    }
}
namespace Unity.Collections {
    public class ReadOnlyAttribute : Attribute {}
    public enum Allocator { Persistent }
    public struct NativeParallelHashSet<T> {
        private HashSet<T> set;
        public NativeParallelHashSet(int size, Allocator a) { set = new(); }
        public bool Contains(T e) => set.Contains(e);
        public bool Add(T e) => set.Add(e);
        public bool IsCreated => set != null;
        public JobHandle Dispose(JobHandle reader) => reader;
        public void Dispose() => set = null;
    }
    public class NativeArray<T> : List<T>, IDisposable {
        public int Length => Count;
        public void Dispose() => Clear();
    }
    public class NativeList<T> : NativeArray<T> { public NativeList(Allocator a) {} }
}
namespace Game.Pathfind {
    [Flags] public enum PathMethod { Pedestrian=1, Road=2, Bicycle=16384 }
    [Flags] public enum EdgeFlags {
        Forward=1, Backward=2, AllowMiddle=4, SingleOnly=8, SecondaryStart=16,
        FreeForward=64, FreeBackward=128, AllowEnter=512, AllowExit=1024
    }
    [Flags] public enum PathFlags { Pending=1, Scheduled=8 }
    public struct PathSpecification { public PathMethod m_Methods; public EdgeFlags m_Flags; }
    public struct CreateActionData { public Entity m_Owner; public PathSpecification m_Specification, m_SecondarySpecification; }
    public struct UpdateActionData { public Entity m_Owner; public PathSpecification m_Specification, m_SecondarySpecification; }
    public struct CreateAction : IDisposable { public NativeArray<CreateActionData> m_CreateData; public void Dispose() {} }
    public struct UpdateAction : IDisposable { public NativeArray<UpdateActionData> m_UpdateData; public void Dispose() {} }
    public class PathfindQueueSystem {
        public record struct Item(PathFlags m_Flags, JobHandle m_Dependencies);
        public class ActionList<T> { public List<Item> m_Items = new(); }
        private ActionList<CreateAction> creates = new();
        private ActionList<UpdateAction> updates = new();
        public ActionList<CreateAction> GetCreateActions() => creates;
        public ActionList<UpdateAction> GetUpdateActions() => updates;
        public void Enqueue() {}
        public PathfindQueueSystem World => this;
        public object Rules;
        public T GetExistingSystemManaged<T>() => (T)Rules;
    }
}
namespace BakaDontJaywalk {
    static class Mod { public static class Log { public static void Info(string s) {} } }
    public partial class Crossings {
        private enum RoadPart { Start=1 }
        private record struct Target(Entity Road, RoadPart Part) {
            public static RoadPart[] AllParts = { RoadPart.Start };
        }
        private int revision;
        private bool dirty = true;
        private bool HasRules = true;
        private Crossings EntityManager => this;
        private bool HasComponent<T>(Entity e) => false;
        private bool Live(Entity e) => true;
        private bool IsRoad(Entity e) => true;
        private RoadPart Parts(Entity e) => RoadPart.Start;
        private NativeArray<Entity> GetRestrictedRoads() => new() { 100 };
        private readonly List<Entity> affected = new(), reviews = new();
        private readonly HashSet<Entity> filtered = new();
        private Entity[] activeLanes = { 1, 2 };
        private void Collect(Target target, List<Entity> lanes) { lanes.Clear(); lanes.AddRange(activeLanes); }
        private void RefreshLane(Entity e) {}
        private void CancelReview(Entity e) => reviews.Remove(e);
        private void QueueReview(Entity e) => reviews.Add(e);
        private static void Check(bool ok, string scenario) {
            if (!ok) throw new Exception("Failed filter test: " + scenario);
        }
        public static void Verify() {
            const PathMethod walk = PathMethod.Pedestrian, car = PathMethod.Road, bike = PathMethod.Bicycle;
            const EdgeFlags retained = EdgeFlags.SingleOnly | EdgeFlags.SecondaryStart;
            const EdgeFlags all = retained | EdgeFlags.Forward | EdgeFlags.Backward | EdgeFlags.AllowMiddle |
                EdgeFlags.FreeForward | EdgeFlags.FreeBackward | EdgeFlags.AllowEnter | EdgeFlags.AllowExit;
            PathSpecification Spec(PathMethod method) => new() { m_Flags = all, m_Methods = method };
            var w = new Crossings();
            var q = new PathfindQueueSystem { Rules = w };
            var creates = new NativeArray<CreateActionData> {
                new() { m_Owner=1, m_Specification=Spec(walk), m_SecondarySpecification=Spec(walk | bike | car) },
                new() { m_Owner=2, m_Specification=Spec(car), m_SecondarySpecification=Spec(bike) },
                new() { m_Owner=3, m_Specification=Spec(walk), m_SecondarySpecification=Spec(walk) }
            };
            var producer = JobHandle.Waiting();
            var filter = producer;
            var create = new CreateAction { m_CreateData = creates };
            RouteFilter.OnCreateEdges.Prefix(q, create, ref filter);
            Check(filter != producer && !filter.IsCompleted && creates[0].m_Specification.m_Flags == all,
                  "main thread does not wait for producer");
            var items = q.GetCreateActions().m_Items;
            items.Add(new(PathFlags.Pending, filter));
            w.DrainFilters();
            producer.Run();
            filter.Run();
            w.DrainFilters();
            Check(w.reviews.Count == 0 && w.batches.Count == 1 && w.batches[0].Hits.Length == 1,
                  "pending graph and exactly one hit for two affected specifications");
            var edge = creates[0];
            Check(edge.m_Specification.m_Methods == walk && edge.m_Specification.m_Flags == retained,
                  "pedestrian edge keeps identity but loses traversal flags");
            Check(edge.m_SecondarySpecification.m_Methods == (car | bike) && edge.m_SecondarySpecification.m_Flags == all,
                  "mixed secondary keeps car and bicycle");
            Check(creates[1].m_Specification.m_Methods == car && creates[1].m_SecondarySpecification.m_Methods == bike
                && creates[2].m_Specification.m_Flags == all && creates[2].m_SecondarySpecification.m_Flags == all,
                "non-pedestrian and unrestricted owners unchanged");
            var writer = JobHandle.Waiting();
            items[0] = new(PathFlags.Scheduled, writer);
            w.DrainFilters();
            Check(w.reviews.Count == 0, "scheduled writer still active");
            writer.Run();
            w.DrainFilters();
            Check(w.reviews.Count == 1 && w.reviews[0] == 1 && w.batches.Count == 0 && creates.Count == 3,
                  "one review after writer, queue retains its array");

            var updates = new NativeArray<UpdateActionData> {
                new() { m_Owner=1, m_Specification=Spec(walk | car), m_SecondarySpecification=Spec(walk) },
                new() { m_Owner=2, m_Specification=Spec(bike), m_SecondarySpecification=Spec(walk) }
            };
            var update = new UpdateAction { m_UpdateData = updates };
            filter = default;
            RouteFilter.OnUpdateEdges.Prefix(q, update, ref filter);
            filter.Run();
            w.DrainFilters(); // action already retired
            Check(updates[0].m_Specification.m_Methods == car && updates[0].m_Specification.m_Flags == all &&
                  updates[1].m_Specification.m_Methods == bike && updates[1].m_SecondarySpecification.m_Flags == retained,
                  "mixed primary and pedestrian-only secondary");
            Check(w.reviews.Count == 2 && w.reviews[1] == 2 && w.batches.Count == 0, "deduplicate across batches");
            w.ForgetClosure(2);
            filter = default;
            RouteFilter.OnUpdateEdges.Prefix(q, update, ref filter);
            w.ForgetClosure(2);
            filter.Run();
            w.DrainFilters();
            Check(!w.filtered.Contains(2) && w.reviews.Count == 1, "obsolete hit discarded after undo");
            filter = default;
            RouteFilter.OnUpdateEdges.Prefix(q, update, ref filter);
            filter.Run();
            w.DrainFilters();
            Check(w.filtered.Contains(2) && w.reviews.Count == 2, "new filter accepted after undo");
            w.activeLanes = new Entity[] { 1, 4 };
            w.dirty = true;
            var replacement = new CreateAction { m_CreateData = new NativeArray<CreateActionData> {
                new() { m_Owner=4, m_Specification=Spec(walk) },
                new() { m_Owner=2, m_Specification=Spec(walk) }
            }};
            filter = default;
            RouteFilter.OnCreateEdges.Prefix(q, replacement, ref filter);
            filter.Run();
            w.DrainFilters();
            Check(w.filtered.SetEquals(new Entity[] {1, 4}) && w.reviews.Count == 2 &&
                  w.reviews.Contains(4) && !w.reviews.Contains(2), "replacement lane gets its own route review");
            Check(replacement.m_CreateData[0].m_Specification.m_Flags == retained &&
                  replacement.m_CreateData[1].m_Specification.m_Flags == all, "only new crossing is filtered");
            w.activeLanes = Array.Empty<Entity>();
            w.RebuildIndex();
            w.DrainFilters();
            Check(!w.snapshot.IsCreated && w.reviews.Count == 0 && w.filtered.Count == 0,
                "final crossing removed without retaining its index or pending review");
            w.ResetFilters();
            w.HasRules = false;
            filter = default;
            RouteFilter.OnUpdateEdges.Prefix(q, update, ref filter);
            Check(filter == default && !w.snapshot.IsCreated && w.batches.Count == 0, "no rules, no job");
        }
    }
}
'@
Add-Type -TypeDefinition "namespace FilterChecks {`n$imports`n$sources`n$fixture`n}"
[FilterChecks.BakaDontJaywalk.Crossings]::Verify()
Write-Output 'Route filter and queue tests passed.'
