using System;
using System.Collections.Generic;
using System.IO;
using Colossal;
using Colossal.Localization;
using Game.SceneFlow;
using Newtonsoft.Json;

namespace BakaDontJaywalk
{
    public enum ToolLanguage
    {
        Automatic, English, Portuguese, Spanish, German, French, Italian,
        Polish, Russian, Japanese, Korean, SimplifiedChinese, TraditionalChinese
    }

    internal sealed class ModLocalization : IDisposable
    {
        private const string Title = "Baka! Don’t Jaywalk!";
        private static readonly (ToolLanguage Language, string Code, string Name)[] Supported =
        {
            (ToolLanguage.English, "en-US", "English (US)"),
            (ToolLanguage.Portuguese, "pt-BR", "Português (Brasil)"),
            (ToolLanguage.Spanish, "es-ES", "Español"),
            (ToolLanguage.German, "de-DE", "Deutsch"),
            (ToolLanguage.French, "fr-FR", "Français"),
            (ToolLanguage.Italian, "it-IT", "Italiano"),
            (ToolLanguage.Polish, "pl-PL", "Polski"),
            (ToolLanguage.Russian, "ru-RU", "Русский"),
            (ToolLanguage.Japanese, "ja-JP", "日本語"),
            (ToolLanguage.Korean, "ko-KR", "한국어"),
            (ToolLanguage.SimplifiedChinese, "zh-CN", "简体中文"),
            (ToolLanguage.TraditionalChinese, "zh-TW", "繁體中文")
        };

        private readonly ModSettings settings;
        private readonly LocalizationManager manager;
        private readonly Dictionary<string, MenuSource> sources = new Dictionary<string, MenuSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ToolLanguage, string> panels = new Dictionary<ToolLanguage, string>();
        private readonly Dictionary<ToolLanguage, Dictionary<string, string>> menus =
            new Dictionary<ToolLanguage, Dictionary<string, string>>();
        private string lastGameLocale;
        private ToolLanguage automatic;
        private bool refreshing;

        internal static bool IsSupported(ToolLanguage language) =>
            language >= ToolLanguage.Automatic && language <= ToolLanguage.TraditionalChinese;

        internal static ToolLanguage Resolve(string code)
        {
            string id = (code ?? "").Replace('_', '-').ToLowerInvariant();
            if (id.StartsWith("zh-hant") || id == "zh-tw" || id == "zh-hk" || id == "zh-mo")
                return ToolLanguage.TraditionalChinese;
            if (id == "zh" || id.StartsWith("zh-")) return ToolLanguage.SimplifiedChinese;
            foreach (var entry in Supported)
            {
                string prefix = entry.Code.Substring(0, 2);
                if (id == prefix || id.StartsWith(prefix + "-", StringComparison.Ordinal))
                    return entry.Language;
            }
            return ToolLanguage.English;
        }

        internal string LabelsJson
        {
            get
            {
                if (settings.Language != ToolLanguage.Automatic) return panels[settings.Language];
                string current = manager.activeLocaleId ?? "";
                if (current != lastGameLocale)
                {
                    lastGameLocale = current;
                    automatic = Resolve(current);
                }
                return panels[automatic];
            }
        }

        internal ModLocalization(ModSettings settings)
        {
            this.settings = settings;
            manager = GameManager.instance.localizationManager;
            foreach (var entry in Supported)
            {
                var labels = Load(entry.Code);
                labels["locale"] = entry.Code;
                panels.Add(entry.Language, JsonConvert.SerializeObject(labels));
                menus.Add(entry.Language, BuildMenu(labels));
            }

            // Bind one source to each game locale, including zh-HANS and zh-HANT.
            // A manual selection changes only this mod's strings.
            var gameLocales = new HashSet<string>(manager.GetSupportedLocales(), StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Supported)
                gameLocales.Add(entry.Code == "zh-CN" ? "zh-HANS" : entry.Code == "zh-TW" ? "zh-HANT" : entry.Code);
            foreach (string code in gameLocales)
            {
                var source = new MenuSource(this, Resolve(code));
                sources.Add(code, source);
                manager.AddSource(code, source);
            }
            manager.onActiveDictionaryChanged += Refresh;
        }

        private static Dictionary<string, string> Load(string code)
        {
            string resource = "BakaDontJaywalk.Localization." + code + ".json";
            using var stream = typeof(ModLocalization).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException("Missing translation " + resource);
            using var reader = new StreamReader(stream);
            return JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd());
        }

        private Dictionary<string, string> BuildMenu(Dictionary<string, string> labels)
        {
            var result = new Dictionary<string, string>
            {
                [settings.GetSettingsLocaleID()] = Title,
                [settings.GetBindingMapLocaleID()] = Title,
                [settings.GetOptionGroupLocaleID(ModSettings.General)] = labels["general"],
                [settings.GetOptionGroupLocaleID(ModSettings.Shortcuts)] = labels["shortcuts"],
                [settings.GetEnumValueLocaleID(ToolLanguage.Automatic)] = labels["automatic"],
                [settings.GetBindingKeyLocaleID(ModSettings.ToggleName)] = labels["toggleTool"],
                [settings.GetBindingKeyLocaleID(ModSettings.UndoName)] = labels["undo"],
                [settings.GetBindingKeyHintLocaleID(ModSettings.ToggleName)] = labels["toggleHint"],
                [settings.GetBindingKeyHintLocaleID(ModSettings.UndoName)] = labels["undoHint"]
            };
            void Option(string property, string text, string hint)
            {
                result[settings.GetOptionLabelLocaleID(property)] = labels[text];
                result[settings.GetOptionDescLocaleID(property)] = labels[hint];
            }
            Option(nameof(ModSettings.Language), "language", "languageHint");
            Option(nameof(ModSettings.ToggleKey), "toggleTool", "toggleHint");
            Option(nameof(ModSettings.UndoKey), "undo", "undoHint");
            Option(nameof(ModSettings.RestoreDefaults), "reset", "resetHint");
            foreach (var entry in Supported)
                result[settings.GetEnumValueLocaleID(entry.Language)] = entry.Name;
            return result;
        }

        internal void Refresh()
        {
            // Switching back to the game's fallback dictionary can reuse previously
            // loaded entries. Reload only if this mod's selected language changed.
            if (refreshing || !sources.TryGetValue(manager.activeLocaleId ?? "", out var source) || !source.NeedsRefresh)
                return;
            refreshing = true;
            try { manager.ReloadActiveLocale(); }
            finally { refreshing = false; }
        }

        public void Dispose()
        {
            manager.onActiveDictionaryChanged -= Refresh;
            foreach (var pair in sources) manager.RemoveSource(pair.Key, pair.Value);
            sources.Clear();
        }

        private sealed class MenuSource : IDictionarySource
        {
            private readonly ModLocalization owner;
            private readonly ToolLanguage gameLanguage;
            private ToolLanguage loaded;
            private ToolLanguage Selected => owner.settings.Language == ToolLanguage.Automatic
                ? gameLanguage : owner.settings.Language;

            internal MenuSource(ModLocalization owner, ToolLanguage gameLanguage)
            {
                this.owner = owner;
                this.gameLanguage = gameLanguage;
            }

            internal bool NeedsRefresh => loaded != Selected;

            public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors,
                Dictionary<string, int> indexCounts)
            {
                loaded = Selected;
                return owner.menus[loaded];
            }

            public void Unload() { }
        }
    }
}
