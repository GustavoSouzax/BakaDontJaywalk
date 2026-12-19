#Requires -Version 7.2
param([string]$GameManaged)
$ErrorActionPreference = 'Stop'

# Run the real controls, targeting geometry, restrictions and history in memory.
# Only vector/Bezier math comes from the game. No game world, disk settings or deploy.
if (-not $GameManaged) {
    $install = $env:CSII_INSTALLATIONPATH
    if (-not $install) { $install = [Environment]::GetEnvironmentVariable('CSII_INSTALLATIONPATH', 'User') }
    if (-not $install) { throw 'Informe -GameManaged com a pasta Cities2_Data\Managed.' }
    $GameManaged = Join-Path $install 'Cities2_Data\Managed'
}
$references = @("$GameManaged\Unity.Mathematics.dll", "$GameManaged\Colossal.Mathematics.dll")
foreach ($library in $references) { [void][Reflection.Assembly]::LoadFrom($library) }
$references += (Get-ChildItem -LiteralPath "$PSHOME\ref" -Filter '*.dll').FullName
$files = foreach ($file in 'CrossingPanel', 'CrossingTool', 'CrossingGeometry', 'Crossings', 'Restriction', 'RuleHistory') {
    Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\src\$file.cs") -Raw
}
$imports = (($files -split '\r?\n') + @('using Game.Input;', 'using UnityEngine.InputSystem;') |
    Where-Object { $_ -match '^using ' } | Sort-Object -Unique) -join "`n"
$sources = ($files -replace '(?m)^using [^;]+;', '') -join "`n"
$fixture = @'
namespace Colossal.Serialization.Entities {
    public interface ISerializable {}
    public interface IWriter { void Write(byte value); }
    public interface IReader { void Read(out byte value); }
    public enum Purpose {}
}
namespace Colossal.UI.Binding {
    public record Binding(string Group, string Name, Delegate Callback);
    public record GetterValueBinding<T>(string G, string N, Func<T> F) : Binding(G, N, F);
    public record TriggerBinding(string G, string N, Action F) : Binding(G, N, F);
    public record TriggerBinding<T>(string G, string N, Action<T> F) : Binding(G, N, F);
}
namespace UnityEngine {
    public record struct Color(float R, float G, float B);
    public static class Time { public static float unscaledTime; }
}
namespace UnityEngine.InputSystem {
    public class Button {
        public bool wasPressedThisFrame, isPressed, released, shouldBeEnabled;
        public bool WasPressedThisFrame() => wasPressedThisFrame;
        public bool WasReleasedThisFrame() => released;
        public bool IsPressed() => isPressed;
    }
    public class Keyboard {
        public static Keyboard current = new();
        public Button escapeKey = new();
    }
}
namespace Unity.Collections {
    public enum Allocator { Temp }
    public class NativeArray<T> : List<T>, IDisposable { public void Dispose() => Clear(); }
}
namespace Unity.Entities {
    public interface IComponentData {}
    public readonly record struct Entity(int Id) {
        public static Entity Null => default;
        public static implicit operator Entity(int id) => new(id);
    }
    public class EntityManager {
        public Dictionary<Entity, Dictionary<Type, object>> Data = new();
        public bool Exists(Entity e) => Data.ContainsKey(e);
        public bool HasComponent<T>(Entity e) => Exists(e) && Data[e].ContainsKey(typeof(T));
        public T GetComponentData<T>(Entity e) => (T)Data[e][typeof(T)];
        public void AddComponentData<T>(Entity e, T value) {
            if (!Exists(e)) Data.Add(e, new());
            Data[e].Add(typeof(T), value);
        }
        public void AddComponent<T>(Entity e) => AddComponentData(e, default(T));
        public void SetComponentData<T>(Entity e, T value) => Data[e][typeof(T)] = value;
        public void RemoveComponent<T>(Entity e) => Data[e].Remove(typeof(T));
        public bool HasBuffer<T>(Entity e) => HasComponent<T[]>(e);
        public T[] GetBuffer<T>(Entity e, bool readOnly) => GetComponentData<T[]>(e);
    }
    public record struct ComponentType(Type Type, bool Excluded) {
        public static ComponentType ReadOnly<T>() => new(typeof(T), false);
        public static ComponentType Exclude<T>() => new(typeof(T), true);
    }
    public class EntityQueryDesc { public ComponentType[] All, Any, None; }
    public record EntityQuery(EntityManager Manager, ComponentType[] Filters) {
        public bool IsEmptyIgnoreFilter => !Matches().Any();
        private IEnumerable<Entity> Matches() => Manager.Data.Keys.Where(e =>
            Filters.All(c => Manager.Data[e].ContainsKey(c.Type) != c.Excluded));
        public NativeArray<Entity> ToEntityArray(Allocator a) {
            var copy = new NativeArray<Entity>(); copy.AddRange(Matches()); return copy;
        }
    }
    public class World {
        private readonly Dictionary<Type, object> systems = new();
        public T GetOrCreateSystemManaged<T>() where T : new() {
            if (!systems.ContainsKey(typeof(T))) systems.Add(typeof(T), new T());
            return (T)systems[typeof(T)];
        }
    }
}
namespace Unity.Jobs { public struct JobHandle { public void Complete() {} } }
namespace Game.Common {
    public struct Created {} public struct Updated {} public struct Deleted {} public struct PathfindUpdated {}
    public struct Owner { public Entity m_Owner; }
}
namespace Game.Pathfind { public record struct PathNode(int Id); }
namespace Game.Input {
    public class InputManager {
        public static InputManager instance = new();
        public bool hasInputFieldFocus;
        public string Pressed;
        public void Press(string chord, Action update) {
            Pressed = chord;
            try { update(); } finally { Pressed = null; }
        }
    }
    // Match the entire binding, modifiers included. Leave text focus and game
    // mode checks to the real C# controllers so regressions there fail the test.
    public class ProxyAction {
        public string Binding;
        public bool Enabled;
        public bool WasPressedThisFrame() => Enabled && !string.IsNullOrEmpty(Binding)
            && InputManager.instance.Pressed == Binding;
    }
}
namespace Game.Net {
    public struct Road : IComponentData {}
    public struct Node : IComponentData { public float3 m_Position; }
    public struct Edge { public Entity m_Start, m_End; }
    public struct Curve { public Bezier4x3 m_Bezier; }
    public struct SubLane { public Entity m_SubLane; }
    public struct ConnectedEdge { public Entity m_Edge; }
    public struct Lane { public PathNode m_StartNode, m_EndNode; }
    public enum PedestrianLaneFlags { Crosswalk=1, Unsafe=2, SideConnection=4 }
    public struct PedestrianLane : IComponentData { public PedestrianLaneFlags m_Flags; }
    public enum Layer { Road=1, PublicTransportRoad=2 }
}
namespace Game.Prefabs { public class PrefabBase {} }
namespace Game.Rendering {
    public class CameraUpdateSystem {}
    public class OverlayRenderSystem {
        public struct Buffer {}
        public Buffer GetBuffer(out JobHandle writers) { writers = default; return default; }
    }
}
namespace Game {
    public enum GameMode { Menu, Game }
    public class GameSystemBase {
        public static World World = new();
        public static EntityManager EntityManager = new();
        public void Init() => OnCreate();
        protected virtual void OnCreate() {}
        protected virtual void OnUpdate() {}
        protected virtual void OnGameLoadingComplete(Purpose purpose, GameMode mode) {}
        protected virtual void OnDestroy() {}
        protected EntityQuery GetEntityQuery(params ComponentType[] types) => new(EntityManager, types);
        protected EntityQuery GetEntityQuery(params EntityQueryDesc[] descriptions) => null; // Network jobs are out of scope.
    }
}
namespace Game.UI {
    public class UISystemBase : GameSystemBase {
        private readonly Dictionary<string, Delegate> bindings = new();
        protected void AddBinding(Binding binding) => bindings.Add(binding.Group + "." + binding.Name, binding.Callback);
        protected void AddUpdateBinding(Binding binding) => AddBinding(binding);
        public bool Has(string name) => bindings.ContainsKey("BakaDontJaywalk." + name);
        public T Read<T>(string name) => ((Func<T>)bindings["BakaDontJaywalk." + name])();
        public void Send(string name) => ((Action)bindings["BakaDontJaywalk." + name])();
        public void Send<T>(string name, T value) => ((Action<T>)bindings["BakaDontJaywalk." + name])(value);
        public void Press(string chord) => InputManager.instance.Press(chord, OnUpdate);
    }
}
namespace Game.Tools {
    public struct Temp {}
    public enum TypeMask { Net }
    public enum CollisionMask { OnGround=1, Overground=2 }
    public struct RaycastHit { public float3 m_HitPosition; }
    public class Raycast { public TypeMask typeMask; public Layer netLayerMask; public CollisionMask collisionMask; }
    public class ToolSystem {
        public GameMode actionMode;
        private ToolBaseSystem active;
        public ToolBaseSystem activeTool {
            get => active;
            set { active?.Stop(); active = value; active?.Start(); }
        }
    }
    public class DefaultToolSystem : ToolBaseSystem {}
    public class ToolBaseSystem : GameSystemBase {
        protected ToolSystem m_ToolSystem => World.GetOrCreateSystemManaged<ToolSystem>();
        protected Raycast m_ToolRaycastSystem = new();
        protected Button applyAction = new(), secondaryApplyAction = new();
        public virtual string toolID => "";
        public virtual PrefabBase GetPrefab() => null;
        public virtual bool TrySetPrefab(PrefabBase prefab) => false;
        public virtual void InitializeRaycast() {}
        protected virtual void OnStartRunning() {}
        protected virtual void OnStopRunning() {}
        protected virtual JobHandle OnUpdate(JobHandle deps) => deps;
        public void Start() => OnStartRunning();
        public void Stop() => OnStopRunning();
        public void Press(string chord) => InputManager.instance.Press(chord, () => Frame());
        private Entity hit;
        private RaycastHit info;
        protected bool GetRaycastResult(out Entity e, out RaycastHit data) {
            e = hit; data = info; return hit != Entity.Null;
        }
        public void Frame(int id = 0, float x = 0, float z = 0, bool click = false, bool held = false, bool right = false) {
            if (m_ToolSystem.activeTool != this) throw new Exception("Inactive tool");
            hit = id; info.m_HitPosition = new float3(x, 0, z);
            applyAction.released = applyAction.isPressed && !held;
            applyAction.wasPressedThisFrame = click;
            applyAction.isPressed = held;
            secondaryApplyAction.wasPressedThisFrame = right;
            OnUpdate(default(JobHandle));
        }
    }
}
namespace BakaDontJaywalk {
    public static class Mod {
        public static NativeSettings Settings = new();
    }
    public class NativeSettings {
        public ProxyAction ToggleAction = new() { Binding = "F6", Enabled = true };
        public ProxyAction UndoAction = new() { Binding = "Ctrl+Z" };
        public void SetUndoEnabled(bool enabled) => UndoAction.Enabled = enabled;
        public string ToggleLabel => ToggleAction.Binding;
        public string UndoLabel => UndoAction.Binding;
        public string LabelsJson = "{\"block\":\"Block\"}";
    }
    public partial class CrossingTool {
        private int cacheRevision;
        private readonly List<Entity> markers = new();
        private void DrawTarget(OverlayRenderSystem.Buffer buffer, Target target, Color color, float width) {}
        private void DrawBlocked(OverlayRenderSystem.Buffer buffer) { _ = cacheRevision; }
    }
    public partial class Crossings {
        private readonly HashSet<Entity> indexed = new();
        private void CreateReview() {} private void ResetReview() {}
        private void ForgetClosure(Entity lane) => filtered.Remove(lane);
        private void ResetFilters() {} private void DrainFilters() {} private void UpdateReview() {}
        private void RebuildIndex() => dirty = false;
        internal void MarkSubmitted(Entity lane) => filtered.Add(lane);
    }
    public static class ControlTests {
        private sealed class SaveByte : IWriter, IReader {
            public byte Value;
            public int Writes;
            public void Write(byte value) { Value = value; Writes++; }
            public void Read(out byte value) => value = Value;
        }
        private static EntityManager em => GameSystemBase.EntityManager;
        private static float3 P(float x, float z) => new float3(x, 0, z);
        private static Curve Line(float3 a, float3 b) => new Curve {
            m_Bezier = new Bezier4x3(a, math.lerp(a,b,1f/3f), math.lerp(a,b,2f/3f), b)
        };
        private static void NodeAt(int id, float3 p, int[] roads, int[] lanes) {
            em.AddComponentData(id, new Node { m_Position = p });
            em.AddComponentData(id, roads.Select(r => new ConnectedEdge { m_Edge = r }).ToArray());
            em.AddComponentData(id, lanes.Select(l => new SubLane { m_SubLane = l }).ToArray());
        }
        private static void RoadBetween(int id, int a, int b) {
            em.AddComponent<Road>(id);
            em.AddComponentData(id, new Edge { m_Start = a, m_End = b });
            em.AddComponentData(id, Line(em.GetComponentData<Node>(a).m_Position, em.GetComponentData<Node>(b).m_Position));
        }
        private static void Walk(int id, int owner, float3 a, float3 b) {
            em.AddComponentData(id, new Owner { m_Owner = owner });
            em.AddComponentData(id, new PedestrianLane { m_Flags = PedestrianLaneFlags.Crosswalk });
            em.AddComponentData(id, Line(a, b));
        }
        private static void CreateMap() {
            // Short road #1, two long approaches #2 and #3. A split crossing at the west end.
            NodeAt(10, P(0,0), new[] {1,2}, new[] {101,102,104});
            NodeAt(11, P(10,0), new[] {1,3}, new[] {103,105});
            NodeAt(12, P(0,70), new[] {2}, Array.Empty<int>());
            NodeAt(13, P(10,70), new[] {3}, Array.Empty<int>());
            RoadBetween(1,10,11); RoadBetween(2,10,12); RoadBetween(3,11,13);
            Walk(101,10,P(1,-2),P(1,0)); Walk(102,10,P(1,0),P(1,2));
            Walk(103,11,P(9,-2),P(9,2)); Walk(104,10,P(-2,1),P(2,1)); Walk(105,11,P(8,1),P(12,1));
        }
        public static int Run() {
            var world = GameSystemBase.World;
            var rules = world.GetOrCreateSystemManaged<Crossings>();
            var tools = world.GetOrCreateSystemManaged<ToolSystem>();
            var tool = world.GetOrCreateSystemManaged<CrossingTool>();
            var panel = new CrossingPanel();
            rules.Init(); tool.Init(); panel.Init(); CreateMap();
            var keys = Keyboard.current;
            var input = InputManager.instance;
            var settings = Mod.Settings;
            int n = 0;
            void Check(bool ok, string test) { if (!ok) throw new Exception(test); ++n; }
            bool B(string binding) => panel.Read<bool>(binding);
            int I(string binding) => panel.Read<int>(binding);
            string S(string binding) => panel.Read<string>(binding);
            void Mode(int value) => panel.Send("setMode", value);
            bool Blocked(int road, RoadPart part) => rules.Blocked(new Target(road, part));

            panel.Press("F6"); panel.Send("toggle"); Mode(4);
            Check(!B("active") && I("mode") == 0 && !settings.UndoAction.Enabled, "Menu guards");
            Check(!panel.Has("shortcut") && !panel.Has("setShortcut"), "No old shortcut picker");
            Check(S("toggleLabel") == "F6" && S("undoLabel") == "Ctrl+Z", "Native action labels");
            Check(S("labels") == settings.LabelsJson, "Panel reads the current language");
            tools.actionMode = GameMode.Game;
            input.hasInputFieldFocus = true; panel.Press("F6"); input.hasInputFieldFocus = false;
            Check(!B("active"), "Typing ignores F6");
            foreach (var chord in new[] {"Ctrl+F6", "Shift+F6", "Alt+F6"}) {
                panel.Press(chord);
                Check(!B("active"), "Modified F6 ignored");
            }
            panel.Press("F6");
            Check(B("active") && settings.UndoAction.Enabled && !B("canUndo") && !B("hasRules"), "Open with F6");
            Mode(-1); Mode(5);
            Check(I("mode") == 0, "Reject out-of-range actions");
            settings.LabelsJson = "{\"block\":\"Bloquear\"}";
            Check(S("labels") == settings.LabelsJson && B("active"), "Language changes while editing");
            foreach (var chord in new[] {"F9", "Alt+J", "Ctrl+Shift+K"}) {
                var previous = settings.ToggleLabel;
                settings.ToggleAction.Binding = chord;
                Check(S("toggleLabel") == chord, "Live binding label for " + chord);
                panel.Press(previous); Check(B("active"), "Old shortcut disabled");
                panel.Press(chord); Check(!B("active") && !settings.UndoAction.Enabled, "Close via " + chord);
                panel.Press(chord); Check(B("active") && settings.UndoAction.Enabled, "Reopen via " + chord);
            }
            settings.ToggleAction.Binding = "";
            panel.Press("Ctrl+Shift+K"); panel.Press("F6");
            Check(B("active") && S("toggleLabel") == "", "Unbind toggle without falling back to F6");
            var reopened = new CrossingPanel(); reopened.Init();
            Check(reopened.Read<string>("toggleLabel") == "", "Recreated panel respects settings");
            settings.ToggleAction.Binding = "F6";

            tool.Frame(1,5,0,click:true);
            Check(I("part") == 0 && !B("hasRules"), "Ambiguous midpoint does not pick either end");
            Mode(1); tool.Frame(101,click:true); tool.Frame(103,click:true);
            Check(Blocked(1,RoadPart.Start) && Blocked(1,RoadPart.End), "Both ends selected");
            rules.BeginEdit(); rules.SetBlocked(new Target(1,RoadPart.Interior), true); rules.EndEdit();
            Mode(3); tool.Frame(1,5,0,click:true);
            Check(I("part") == 1 && !B("hasRules"), "Restore on a 10 m road clears all three parts");
            panel.Send("undo"); tool.Frame();
            Check(Target.AllParts.All(p => Blocked(1,p)) && I("feedback") == 1, "Restore is one undo");
            panel.Send("clearAll"); tool.Frame();
            Check(!B("hasRules") && I("feedback") == 2, "Clear city");
            UnityEngine.Time.unscaledTime += 3;
            Check(I("feedback") == 0, "Feedback expires");

            panel.Send("setContinuous", true);
            Mode(4); tool.Frame(10,click:true,held:true);
            Check(I("part") == 8 && I("connections") == 3 && B("blocked") && I("feedback") == 4, "Intersection totals");
            Check(Blocked(1,RoadPart.Start) && Blocked(2,RoadPart.Start) && !Blocked(1,RoadPart.End), "Only selected node");
            rules.MarkSubmitted(101); tool.Frame(10,held:true);
            Check(I("filtered") == 1 && I("connections") == 3, "Submitted count is distinct");
            tool.Frame(11,held:true);
            Check(!Blocked(1,RoadPart.End), "Holding does not paint intersections");
            tool.Frame(); tool.Frame(10,click:true);
            panel.Send("undo"); tool.Frame(10);
            Check(!B("hasRules") && I("filtered") == 0, "Single undo for all arms despite a duplicate click");
            tool.Frame(10,click:true); tool.Frame(101,right:true);
            Check(!Blocked(1,RoadPart.Start) && Blocked(2,RoadPart.Start) && !B("blocked"), "Right-click one detected arm");
            panel.Send("undo"); tool.Frame(10);
            Check(B("blocked"), "Undo one arm restores the intersection");
            panel.Send("clearAll"); tool.Frame();
            Check(!B("hasRules") && B("canUndo"), "Clear several roads");
            panel.Send("undo"); tool.Frame(10);
            Check(B("blocked") && Blocked(1,RoadPart.Start) && Blocked(2,RoadPart.Start), "City reset is one undo");
            panel.Send("clearAll"); tool.Frame();
            tool.Frame(2,0,35,click:true);
            Check(I("part") == 0 && I("feedback") == 3, "Missing intersection");

            Mode(1);
            tool.Frame(2,0,35,click:true,held:true); tool.Frame(2,0,35,held:true);
            tool.Frame(3,10,35,held:true); tool.Frame();
            Check(B("continuous") && Blocked(2,RoadPart.Interior) && Blocked(3,RoadPart.Interior), "Drag visits both roads");
            Mode(4); tool.Frame(2,0,16,right:true);
            Check(I("part") == 8 && Blocked(2,RoadPart.Interior), "Group right-click cannot silently clear the road");
            foreach (var chord in new[] {"Z", "Ctrl+Shift+Z", "Ctrl+Alt+Z"}) {
                tool.Press(chord);
                Check(B("hasRules"), "Only exact Ctrl+Z undoes the drag");
            }
            input.hasInputFieldFocus = true; tool.Press("Ctrl+Z"); input.hasInputFieldFocus = false;
            Check(B("hasRules"), "Typing ignores Ctrl+Z");
            tool.Press("Ctrl+Z");
            Check(!B("hasRules") && I("feedback") == 1, "Ctrl+Z undoes entire drag");
            Mode(1); tool.Frame(2,0,35,click:true); tool.Frame(3,10,35,click:true);
            Mode(2); tool.Frame(2,0,35,click:true,held:true); tool.Frame(3,10,35,held:true);
            Check(!B("hasRules"), "Allow drag");
            panel.Send("undo"); tool.Frame();
            Check(Blocked(2,RoadPart.Interior) && Blocked(3,RoadPart.Interior), "Undo active drag");
            tool.Frame(2,0,35,right:true);
            Check(!Blocked(2,RoadPart.Interior) && Blocked(3,RoadPart.Interior), "Right-click allows only the selected road");
            Mode(1); tool.Frame(2,0,35,click:true,held:true); Mode(2); tool.Frame(3,10,35,held:true);
            Check(Blocked(3,RoadPart.Interior), "Changing mode cancels a held stroke");
            settings.UndoAction.Binding = "";
            tool.Press("Ctrl+Z");
            Check(S("undoLabel") == "" && Blocked(2,RoadPart.Interior), "Unbound undo ignores Ctrl+Z");
            settings.UndoAction.Binding = "Alt+U";
            tool.Press("Ctrl+Z"); tool.Press("U"); tool.Press("Ctrl+Alt+U");
            Check(S("undoLabel") == "Alt+U" && Blocked(2,RoadPart.Interior), "Remap undo and reject other chords");
            input.hasInputFieldFocus = true; tool.Press("Alt+U"); input.hasInputFieldFocus = false;
            Check(Blocked(2,RoadPart.Interior), "Typing ignores remapped undo");
            tool.Press("Alt+U");
            Check(!Blocked(2,RoadPart.Interior) && Blocked(3,RoadPart.Interior), "Cancelled stroke commits once");
            keys.escapeKey.wasPressedThisFrame = true; tool.Frame(); keys.escapeKey.wasPressedThisFrame = false;
            Check(!B("active") && !settings.UndoAction.Enabled && I("part") == 0, "Esc closes, resets hover and disables undo");
            panel.Send("clearAll"); panel.Send("undo"); panel.Send("toggle"); tool.Frame();
            Check(I("mode") == 0 && Blocked(3,RoadPart.Interior) && !Blocked(2,RoadPart.Interior), "Inactive commands ignored");
            for (byte mask = 0; mask < 8; mask++) {
                var stored = new SaveByte { Value = mask };
                var restriction = new CrossingRestriction();
                restriction.Deserialize(stored);
                var expected = ((mask & 1) != 0 ? RoadPart.Interior : RoadPart.None)
                    | ((mask & 2) != 0 ? RoadPart.Start : RoadPart.None)
                    | ((mask & 4) != 0 ? RoadPart.End : RoadPart.None);
                restriction.Serialize(stored);
                Check(restriction.Parts == expected && stored.Value == mask && stored.Writes == 1, "0.2.6 save mask " + mask);
            }
            var history = new RuleHistory();
            for (int index = 1; index <= 33; index++) {
                history.Begin();
                history.Record(index, RoadPart.Start);
                history.Record(index, RoadPart.End);
                history.Commit();
            }
            for (int index = 33; index > 1; index--)
                Check(history.Pop()[index] == RoadPart.Start, "Undo keeps the first state for road " + index);
            Check(!history.CanUndo, "History retains the last 32 edits");
            history.Begin(); history.Record(1, RoadPart.Interior); history.Clear();
            Check(!history.CanUndo, "Reset discards unfinished edits");
            return n;
        }
    }
}
'@
Add-Type -TypeDefinition ("using System.Linq;`n" + $imports + "`n" + $sources + "`n" + $fixture) -ReferencedAssemblies $references
$count = [BakaDontJaywalk.ControlTests]::Run()
Write-Output "$count testes de controles passaram."
