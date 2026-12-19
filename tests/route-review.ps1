# Run the actual route reviewer against a small in-memory ECS substitute in PowerShell 7.
$ErrorActionPreference = 'Stop'
$review = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\src\RouteReview.cs') -Raw
$fixture = @'
namespace Game.Common { public struct Deleted {} }
namespace Game.Tools { public struct Temp {} }
namespace Game.Creatures {
    public struct Human {}
    public struct CurrentVehicle {}
    public struct HumanCurrentLane { public Entity m_Lane; }
}
namespace Game.Pathfind {
    [Flags] public enum PathFlags { Pending=1, Failed=2, Obsolete=4, Scheduled=8, Updated=32 }
    public struct PathOwner { public PathFlags m_State; public int m_ElementIndex; }
    public struct PathElement { public Entity m_Target; }
}
namespace Unity.Collections {
    public enum Allocator { Temp }
    public class NativeArray<T> : IDisposable {
        public T[] Data;
        public int Length => Data.Length;
        public static void Copy(NativeArray<T> source, T[] dest, int n) => Array.Copy(source.Data, dest, n);
        public void Dispose() => Array.Clear(Data, 0, Data.Length);
    }
}
namespace Unity.Entities {
    public readonly record struct Entity(int Id) {
        public static Entity Null => default;
        public static implicit operator Entity(int id) => new Entity(id);
    }
    public struct ComponentType {
        public static Type ReadOnly<T>() => typeof(T);
        public static Type ReadWrite<T>() => typeof(T);
    }
    public class EntityQueryDesc { public Type[] All, Any, None; }
    public class EntityQuery {
        public List<Entity> People = new();
        public bool MatchesIgnoreFilter(Entity e) => true;
        public NativeArray<Entity> ToEntityArray(Allocator a) => new() { Data = People.ToArray() };
    }
}
namespace BakaDontJaywalk {
    static class Mod { public static class Log { public static void Info(string s) {} } }
    public partial class Crossings {
        private readonly record struct Target(int Part) {
            public bool Valid => Part != 0;
            public bool Matches(Target other) => Valid && Part == other.Part;
        }
        // Lanes 1 and 2 are halves of one crossing, lane 3 is elsewhere, 9 is sidewalk.
        private Target TargetOf(Entity e) => new(e.Id == 1 || e.Id == 2 ? 1 : e.Id == 3 ? 2 : 0);
        private bool BlocksLane(Entity e) => TargetOf(e).Valid;
        private sealed class Person {
            public bool Riding;
            public HumanCurrentLane Current;
            public PathOwner Path;
            public PathElement[] Steps;
            public int Reads;
            public bool Marked => (Path.m_State & PathFlags.Obsolete) != 0;
        }
        private readonly Dictionary<Entity, Person> people = new();
        private Crossings EntityManager => this;
        private bool Live(Entity e) => people.ContainsKey(e);
        private bool HasComponent<T>(Entity e) => typeof(T) == typeof(CurrentVehicle) && people[e].Riding;
        private T GetComponentData<T>(Entity e) {
            var p = people[e];
            if (typeof(T) == typeof(PathOwner)) return (T)(object)p.Path;
            if (p.Riding) throw new Exception("Passenger has no HumanCurrentLane");
            return (T)(object)p.Current;
        }
        private void SetComponentData(Entity e, PathOwner path) {
            if (people[e].Riding) throw new Exception("Passenger edited on board");
            people[e].Path = path;
        }
        private PathElement[] GetBuffer<T>(Entity e, bool ro) { people[e].Reads++; return people[e].Steps; }
        private EntityQuery GetEntityQuery(EntityQueryDesc query) {
            Check(Array.IndexOf(query.Any, typeof(CurrentVehicle)) >= 0, "passengers included");
            return new EntityQuery();
        }
        private Person Add(int current, params int[] steps) {
            Entity id = 100 + people.Count;
            var p = new Person { Steps = Array.ConvertAll(steps, n => new PathElement { m_Target = n }) };
            p.Current.m_Lane = current;
            people.Add(id, p);
            routeOwners.People.Add(id);
            return p;
        }
        private static void Check(bool ok, string scenario) {
            if (!ok) throw new Exception("Failed route test: " + scenario);
        }
        private void Tick(int n) { for (int i = 0; i < n; ++i) UpdateReview(); }
        public static void Verify() {
            var w = new Crossings();
            w.CreateReview();
            var midway = w.Add(1, 2, 9);
            var reentry = w.Add(1, 1, 2, 9, 1);
            var past = w.Add(9, 1, 9);
            past.Path.m_ElementIndex = 1;
            var waiting = w.Add(9, 1);
            waiting.Path.m_State = PathFlags.Pending;
            var failed = w.Add(9, 2);
            failed.Path.m_State = PathFlags.Failed;
            var rider = w.Add(0, 9, 2);
            var unrelated = w.Add(0, 3);
            rider.Riding = unrelated.Riding = true;
            w.QueueReview(1);
            w.QueueReview(2);
            w.UpdateReview();
            Check(!midway.Marked && reentry.Marked && !past.Marked, "split crossing, re-entry and past lanes");
            Check(!failed.Marked && !waiting.Marked && w.deferredRoutes.Count == 2, "pending and failed");
            waiting.Path.m_State = PathFlags.Scheduled;
            w.Tick(RetryInterval);
            Check(!waiting.Marked && rider.Reads == 1 && unrelated.Reads == 1, "no rescanning on board");
            waiting.Path.m_State = PathFlags.Updated;
            rider.Riding = false;
            w.Tick(RetryInterval);
            Check(waiting.Path.m_State == (PathFlags.Updated | PathFlags.Obsolete), "preserve flags");
            Check(rider.Marked && w.deferredRoutes.Count == 0, "review on exit");

            rider.Path.m_State = 0;
            rider.Riding = true;
            w.QueueReview(2);
            w.QueueReview(1);
            w.UpdateReview();
            w.CancelReview(2);
            w.Tick(RetryInterval);
            Check(!rider.Marked && w.deferredRoutes.Count == 0, "partial cancellation");

            w = new Crossings();
            w.CreateReview();
            var first = w.Add(9, 3);
            for (int i = 1; i < OwnersPerUpdate; ++i) w.Add(9, 9);
            var last = w.Add(9, 1);
            w.QueueReview(1);
            w.UpdateReview();
            Check(!last.Marked, "bounded work");
            w.QueueReview(3);
            w.UpdateReview();
            Check(last.Marked, "previous scan finishes");
            w.UpdateReview();
            Check(first.Marked, "new closure revisits earlier owners");
            w.ResetReview();
            Check(w.ownerCount == 0 && w.reviewLanes.Count == 0, "world reset");
        }
    }
}
'@
Add-Type -TypeDefinition ($review + [Environment]::NewLine + $fixture)
[BakaDontJaywalk.Crossings]::Verify()
Write-Output 'Route review tests passed.'
