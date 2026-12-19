using System;
using Colossal.UI.Binding;
using Game;
using Game.Input;
using Game.Tools;
using Game.UI;

namespace BakaDontJaywalk
{
    public partial class CrossingPanel : UISystemBase
    {
        private const string Group = "BakaDontJaywalk";
        private ToolSystem tools;
        private CrossingTool tool;
        private bool Active => tools.actionMode == GameMode.Game && tools.activeTool == tool;

        protected override void OnCreate()
        {
            base.OnCreate();
            tools = World.GetOrCreateSystemManaged<ToolSystem>();
            tool = World.GetOrCreateSystemManaged<CrossingTool>();
            var rules = World.GetOrCreateSystemManaged<Crossings>();
            Bind("labels", () => Mod.Settings?.LabelsJson ?? "");
            Bind("toggleLabel", () => Mod.Settings?.ToggleLabel ?? "");
            Bind("undoLabel", () => Mod.Settings?.UndoLabel ?? "");
            Bind("active", () => Active);
            Bind("mode", () => (int)tool.Mode);
            Bind("part", () => tool.HoverPart);
            Bind("blocked", () => tool.HoverBlocked);
            Bind("connections", () => tool.HoverConnections);
            Bind("filtered", () => tool.HoverFiltered);
            Bind("feedback", () => tool.Feedback);
            Bind("canUndo", () => rules.CanUndo);
            Bind("hasRules", () => rules.HasRules);
            Bind("continuous", () => tool.Continuous);
            AddBinding(new TriggerBinding(Group, "toggle", Toggle));
            AddBinding(new TriggerBinding(Group, "undo", () => { if (Active && rules.CanUndo) tool.Undo(); }));
            AddBinding(new TriggerBinding(Group, "clearAll", () => { if (Active && rules.HasRules) tool.ClearAll(); }));
            AddBinding(new TriggerBinding<bool>(Group, "setContinuous", value => { if (Active) tool.SetContinuous(value); }));
            AddBinding(new TriggerBinding<int>(Group, "setMode", value =>
            {
                if (Active && value >= 0 && value <= (int)CrossingTool.Operation.BlockIntersection)
                    tool.SetMode((CrossingTool.Operation)value);
            }));
        }

        private void Bind<T>(string name, Func<T> getter) =>
            AddUpdateBinding(new GetterValueBinding<T>(Group, name, getter));

        private void Toggle()
        {
            if (tools.actionMode != GameMode.Game) return;
            if (Active) tool.ExitTool();
            else tools.activeTool = tool;
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (tools.actionMode == GameMode.Game && InputManager.instance?.hasInputFieldFocus != true &&
                Mod.Settings?.ToggleAction?.WasPressedThisFrame() == true)
                Toggle();
        }
    }
}
