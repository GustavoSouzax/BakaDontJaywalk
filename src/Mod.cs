using Game;
using Game.Modding;
using HarmonyLib;
using Colossal.Logging;

namespace BakaDontJaywalk
{
    public sealed class Mod : IMod
    {
        private const string Id = "citiesmods.BakaDontJaywalk";
        internal static readonly ILog Log = LogManager.GetLogger(Id);
        private Harmony harmony;

        public void OnLoad(UpdateSystem updates)
        {
            harmony = new Harmony(Id);
            try
            {
                harmony.PatchAll(typeof(Mod).Assembly);
                updates.UpdateAt<Crossings>(SystemUpdatePhase.ToolUpdate);
                updates.UpdateAt<CrossingTool>(SystemUpdatePhase.ToolUpdate);
                updates.UpdateAt<CrossingPanel>(SystemUpdatePhase.UIUpdate);
                Log.Info("Baka! Don’t Jaywalk! 0.2.4-dev");
            }
            catch
            {
                harmony.UnpatchAll(Id);
                throw;
            }
        }

        public void OnDispose()
        {
            harmony?.UnpatchAll(Id);
            var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
                world.GetExistingSystemManaged<Crossings>()?.RefreshSavedRules();
        }
    }
}
