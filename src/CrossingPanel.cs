using Colossal.UI.Binding;
using Game.Tools;
using Game.UI;

namespace BakaDontJaywalk
{
    public partial class CrossingPanel : UISystemBase
    {
        private const string Group = "BakaDontJaywalk";
        protected override void OnCreate()
        {
            base.OnCreate();
            var tools = World.GetOrCreateSystemManaged<ToolSystem>();
            var tool = World.GetOrCreateSystemManaged<CrossingTool>();
            AddUpdateBinding(new GetterValueBinding<bool>(Group, "active", () => tools.activeTool == tool));
            AddUpdateBinding(new GetterValueBinding<int>(Group, "mode", () => (int)tool.Mode));
            AddUpdateBinding(new GetterValueBinding<int>(Group, "part", () => (int)tool.HoverPart));
            AddUpdateBinding(new GetterValueBinding<bool>(Group, "blocked", () => tool.HoverBlocked));
            AddUpdateBinding(new GetterValueBinding<int>(Group, "connections", () => tool.HoverConnections));
            AddBinding(new TriggerBinding(Group, "toggle", () =>
            {
                if (tools.activeTool == tool) tool.ExitTool();
                else tools.activeTool = tool;
            }));
            AddBinding(new TriggerBinding<int>(Group, "setMode", value =>
            {
                if (tools.activeTool == tool && value >= 0 && value <= (int)CrossingTool.Operation.RestoreRoad)
                    tool.Mode = (CrossingTool.Operation)value;
            }));
        }
    }
}
