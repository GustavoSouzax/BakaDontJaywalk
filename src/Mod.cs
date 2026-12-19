using Game;
using Game.Modding;
using HarmonyLib;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;

namespace BakaDontJaywalk
{
    public sealed class Mod : IMod
    {
        private const string Id = "citiesmods.BakaDontJaywalk";
        internal static readonly ILog Log = LogManager.GetLogger(Id);
        internal static ModSettings Settings { get; private set; }
        private Harmony harmony;

        public void OnLoad(UpdateSystem updates)
        {
            harmony = new Harmony(Id);
            try
            {
                // ModSetting tracks the last instance created for a mod.
                var defaults = new ModSettings(this);
                Settings = new ModSettings(this);
                Settings.RegisterInOptionsUI();
                Settings.RegisterKeyBindings();
                AssetDatabase.global.LoadSettings(ModSettings.StorageName, Settings, defaults);
                Settings.Initialize();

                harmony.PatchAll(typeof(Mod).Assembly);
                updates.UpdateAt<Crossings>(SystemUpdatePhase.ToolUpdate);
                updates.UpdateBefore<CrossingNetwork, Game.Pathfind.LanesModifiedSystem>(SystemUpdatePhase.ModificationEnd);
                updates.UpdateAt<CrossingTool>(SystemUpdatePhase.ToolUpdate);
                updates.UpdateAt<CrossingPanel>(SystemUpdatePhase.UIUpdate);
                Log.Info("Baka! Don’t Jaywalk! 0.3.0");
            }
            catch
            {
                harmony.UnpatchAll(Id);
                ReleaseSettings();
                throw;
            }
        }

        public void OnDispose()
        {
            harmony?.UnpatchAll(Id);
            ReleaseSettings();
            var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world != null && world.IsCreated)
                world.GetExistingSystemManaged<Crossings>()?.ReleaseGraph();
        }

        private static void ReleaseSettings()
        {
            var settings = Settings;
            Settings = null;
            settings?.Unregister();
        }
    }
}
