#Requires -Version 7.2
# Exercise the actual settings and localization classes without loading the game or writing preferences.
$ErrorActionPreference = 'Stop'
$files = foreach ($file in 'ModSettings.cs', 'ModLocalization.cs') {
    Get-Content -LiteralPath (Join-Path $PSScriptRoot "../src/$file") -Raw
}
$imports = (($files -split '\r?\n') + @('using System.Linq;', 'using System.Reflection;') |
    Where-Object { $_ -match '^using ' } | Sort-Object -Unique) -join "`n"
$sources = ($files -replace '(?m)^using [^;]+;', '') -join "`n"
# Add-Type does not embed the project's resources. Resolve the same names against the local files.
$sources = $sources.Replace('typeof(ModLocalization).Assembly.GetManifestResourceStream(resource)', 'SettingsTest.ReadResource(resource)')
$fixture = @'
namespace Colossal.IO.AssetDatabase {
    public sealed class FileLocationAttribute : Attribute {
        public string Name;
        public FileLocationAttribute(string name) => Name = name;
    }
}
namespace Game.Modding { public interface IMod {} }
namespace Game.Input {
    public enum ActionType { Button }
    public enum RebindOptions { All }
    public enum ModifierOptions { Allow }
    public enum BindingKeyboard { F6, Z }
    public static class Usages { public const string kDefaultUsage = "Default", kToolUsage = "Tool"; }
    public sealed class ProxyAction { public bool shouldBeEnabled; public ProxyBinding Binding; }
    public record struct Modifier(string m_Path);
    public record struct ProxyBinding(string path, params Modifier[] modifiers) {
        public bool isSet => !string.IsNullOrWhiteSpace(path);
    }
}
namespace UnityEngine.InputSystem {
    public static class InputControlPath {
        [Flags] public enum HumanReadableStringOptions { OmitDevice = 1, UseShortNames = 2 }
        public static string ToHumanReadableString(string path, HumanReadableStringOptions options) =>
            options.HasFlag(HumanReadableStringOptions.OmitDevice) ? path.Split('/').Last() : path;
    }
}
namespace Game.Settings {
    public sealed class SettingsUISectionAttribute : Attribute {
        public string Group;
        public SettingsUISectionAttribute(string group) => Group = group;
    }
    public sealed class SettingsUIGroupOrderAttribute : Attribute { public SettingsUIGroupOrderAttribute(params string[] groups) {} }
    public sealed class SettingsUIShowGroupNameAttribute : Attribute { public SettingsUIShowGroupNameAttribute(params string[] groups) {} }
    public sealed class SettingsUIButtonAttribute : Attribute {}
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class SettingsUIKeyboardActionAttribute : Attribute {
        public string Name;
        public string[] Usages;
        public bool Optional;
        public SettingsUIKeyboardActionAttribute(string name, Game.Input.ActionType type, RebindOptions rebindOptions,
            ModifierOptions modifierOptions, bool canBeEmpty, string[] usages) =>
            (Name, Optional, Usages) = (name, canBeEmpty, usages);
    }
    public sealed class SettingsUIKeyboardBindingAttribute : Attribute {
        public string Action;
        public ProxyBinding Default;
        public SettingsUIKeyboardBindingAttribute(BindingKeyboard key, string name, bool ctrl = false) =>
            (Action, Default) = (name, new ProxyBinding("<Keyboard>/" + key, ctrl ? new[] { new Modifier("<Keyboard>/Ctrl") } : Array.Empty<Modifier>()));
    }
    public abstract class ModSetting {
        public bool keyBindingRegistered, Removed;
        public int Resets;
        private readonly Dictionary<string, ProxyAction> actions = new();
        protected ModSetting(IMod mod) {}
        public abstract void SetDefaults();
        public string GetSettingsLocaleID() => "title";
        public string GetBindingMapLocaleID() => "map";
        public string GetOptionGroupLocaleID(string id) => "group." + id;
        public string GetEnumValueLocaleID(Enum value) => "enum." + value;
        public string GetBindingKeyLocaleID(string id) => "key." + id;
        public string GetBindingKeyHintLocaleID(string id) => "keyHint." + id;
        public string GetOptionLabelLocaleID(string id) => "option." + id;
        public string GetOptionDescLocaleID(string id) => "hint." + id;
        public void RegisterKeyBindings() {
            foreach (var attr in GetType().GetCustomAttributes<SettingsUIKeyboardActionAttribute>())
                actions.Add(attr.Name, new ProxyAction());
            keyBindingRegistered = true;
            ApplyDefaults();
        }
        private void ApplyDefaults() {
            foreach (var p in GetType().GetProperties()) {
                var binding = p.GetCustomAttribute<SettingsUIKeyboardBindingAttribute>();
                if (binding == null) continue;
                if (!actions.ContainsKey(binding.Action)) throw new Exception("Missing action: " + binding.Action);
                p.SetValue(this, binding.Default);
            }
        }
        public void ResetKeyBindings() { Resets++; ApplyDefaults(); }
        protected void ApplyKeyBindings() {
            foreach (var p in GetType().GetProperties()) {
                var attr = p.GetCustomAttribute<SettingsUIKeyboardBindingAttribute>();
                if (attr != null) actions[attr.Action].Binding = (ProxyBinding)p.GetValue(this);
            }
        }
        public ProxyAction GetAction(string name) => actions[name];
        public void UnregisterInOptionsUI() => Removed = true;
    }
}
namespace Newtonsoft.Json {
    public static class JsonConvert {
        public static T DeserializeObject<T>(string json) => System.Text.Json.JsonSerializer.Deserialize<T>(json);
        public static string SerializeObject(object obj) => System.Text.Json.JsonSerializer.Serialize(obj);
    }
}
namespace Game.SceneFlow {
    public sealed class GameManager {
        public static readonly GameManager instance = new();
        public LocalizationManager localizationManager = new();
    }
}
namespace Colossal.Localization {
    public interface IDictionaryEntryError {}
    public interface IDictionarySource {
        IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> counts);
        void Unload();
    }
    public sealed class LocalizationManager {
        public string activeLocaleId { get; private set; } = "en-US";
        public string[] Locales;
        public string[] GetSupportedLocales() => Locales;
        public event Action onActiveDictionaryChanged;
        public int Listeners => onActiveDictionaryChanged?.GetInvocationList().Length ?? 0;
        public int Reloads;
        public Dictionary<string, IDictionarySource> Sources = new();
        public Dictionary<string, string> Menu = new();
        public void AddSource(string id, IDictionarySource source) {
            Sources.Add(id, source);
            if (id == activeLocaleId) Change(id);
        }
        public void RemoveSource(string id, IDictionarySource source) {
            if (Sources[id] != source) throw new Exception("Wrong source");
            source.Unload();
            Sources.Remove(id);
        }
        public void Change(string id) {
            activeLocaleId = id;
            Menu = new Dictionary<string, string>(Sources[id].ReadEntries(new List<IDictionaryEntryError>(), new()));
            onActiveDictionaryChanged?.Invoke();
        }
        public void ReloadActiveLocale() {
            if (++Reloads > 80) throw new Exception("Recursive dictionary reload");
            Change(activeLocaleId);
        }
    }
}
namespace BakaDontJaywalk {
    public static class SettingsTest {
        private static string root;
        public static Stream ReadResource(string name) {
            const string prefix = "BakaDontJaywalk.Localization.";
            if (!name.StartsWith(prefix) || !name.EndsWith(".json")) throw new Exception("Invalid resource name");
            return File.OpenRead(Path.Combine(root, name.Substring(prefix.Length)));
        }
        public static int Run(string directory) {
            root = directory;
            int checks = 0;
            void Check(bool ok, string reason) {
                if (!ok) throw new Exception(reason);
                checks++;
            }
            var codes = new Dictionary<ToolLanguage, string> {
                [ToolLanguage.English]="en-US", [ToolLanguage.Portuguese]="pt-BR", [ToolLanguage.Spanish]="es-ES",
                [ToolLanguage.German]="de-DE", [ToolLanguage.French]="fr-FR", [ToolLanguage.Italian]="it-IT",
                [ToolLanguage.Polish]="pl-PL", [ToolLanguage.Russian]="ru-RU", [ToolLanguage.Japanese]="ja-JP",
                [ToolLanguage.Korean]="ko-KR", [ToolLanguage.SimplifiedChinese]="zh-CN", [ToolLanguage.TraditionalChinese]="zh-TW"
            };
            var aliases = new Dictionary<string, string> {
                ["en-GB"]="en-US", ["PT_br"]="pt-BR", ["pt-PT"]="pt-BR", ["es-MX"]="es-ES",
                ["fr-CA"]="fr-FR", ["de"]="de-DE", ["zh-HANS"]="zh-CN", ["zh-HANT"]="zh-TW",
                ["zh-Hant-HK"]="zh-TW", ["zh_HK"]="zh-TW", ["zh-MO"]="zh-TW", ["zh"]="zh-CN", ["fi-FI"]="en-US"
            };
            var m = GameManager.instance.localizationManager = new LocalizationManager();
            m.Locales = codes.Values.Concat(aliases.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var s = new ModSettings(null);
            Check(s.Language == ToolLanguage.Automatic && s.LabelsJson == "", "Startup before registration");
            Check(typeof(ModSettings).GetCustomAttribute<FileLocationAttribute>().Name == "BakaDontJaywalk", "Settings storage key");
            foreach (var p in new[]{"Language", "ToggleKey", "UndoKey", "RestoreDefaults"})
                Check(typeof(ModSettings).GetProperty(p).GetCustomAttribute<SettingsUISectionAttribute>().Group ==
                    (p == "Language" ? "General" : "Shortcuts"), "Wrong group " + p);
            var keys = typeof(ModSettings).GetCustomAttributes<SettingsUIKeyboardActionAttribute>().ToDictionary(x => x.Name);
            Check(keys.Count == 2 && keys.Values.All(k => k.Optional), "Two unbindable actions");
            Check(keys["ToggleTool"].Usages.Contains(Usages.kDefaultUsage) && keys["ToggleTool"].Usages.Contains(Usages.kToolUsage)
                  && keys["UndoEdit"].Usages.SequenceEqual(new[]{Usages.kToolUsage}), "Input contexts");
            s.SetDefaults();
            Check(s.Resets == 0, "No reset before registration");
            s.RegisterKeyBindings();
            s.Initialize();
            Check(m.Listeners == 1 && m.Sources.Count == m.Locales.Length, "Locale registration");
            Check(s.ToggleAction.shouldBeEnabled && !s.UndoAction.shouldBeEnabled, "Startup input state");
            Check(s.ToggleLabel == "F6" && s.UndoLabel == "Ctrl+Z", "Default keys");
            s.SetUndoEnabled(true);
            Check(s.UndoAction.shouldBeEnabled, "Enable undo");
            s.ToggleKey = new ProxyBinding("<Keyboard>/K", new Modifier("Ctrl"), new Modifier(""), new Modifier("Alt"));
            s.UndoKey = new ProxyBinding("<Keyboard>/U", new Modifier("Shift"));
            Check(s.ToggleLabel == "Ctrl+Alt+K" && s.UndoLabel == "Shift+U", "Rebound labels");
            s.UndoKey = s.ToggleKey = default;
            Check(s.ToggleLabel == "" && s.UndoLabel == "", "Unbound labels");
            Check(ModLocalization.Resolve(null) == ToolLanguage.English && ModLocalization.Resolve("") == ToolLanguage.English,
                  "No locale supplied");
            void Verify(string code) {
                var labels = JsonConvert.DeserializeObject<Dictionary<string,string>>(s.LabelsJson);
                var expected = JsonConvert.DeserializeObject<Dictionary<string,string>>(File.ReadAllText(Path.Combine(root, code + ".json")));
                Check(labels["locale"] == code && expected.All(kv => labels[kv.Key] == kv.Value), "Panel " + code);
                Check(m.Menu["option.Language"] == expected["language"] && m.Menu["enum.Automatic"] == expected["automatic"]
                    && m.Menu["group.General"] == expected["general"] && m.Menu["group.Shortcuts"] == expected["shortcuts"]
                    && m.Menu["option.RestoreDefaults"] == expected["reset"], "Localized menu " + code);
                Check(m.Menu["key.ToggleTool"] == expected["toggleTool"] && m.Menu["key.UndoEdit"] == expected["undo"]
                    && m.Menu["hint.ToggleKey"] == expected["toggleHint"] && m.Menu["hint.UndoKey"] == expected["undoHint"],
                    "Binding labels " + code);
                Check(codes.Keys.Select(k => m.Menu["enum." + k]).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Count() == 12,
                    "Dropdown options " + code);
            }
            foreach (var code in codes.Values) { m.Change(code); Verify(code); }
            foreach (var alias in aliases) { m.Change(alias.Key); Verify(alias.Value); }
            m.Change("de-DE");
            foreach (var choice in codes) {
                s.Language = choice.Key;
                Check(m.activeLocaleId == "de-DE", "Manual selection never changes game locale");
                Verify(choice.Value);
                var reloads = m.Reloads;
                s.Language = choice.Key;
                Check(m.Reloads == reloads, "Identical selection does not reload");
            }
            m.Change("pt-BR");
            Verify("zh-TW");
            s.Language = (ToolLanguage)999;
            Check(s.Language == ToolLanguage.Automatic, "Unknown persisted choice");
            Verify("pt-BR");
            s.Language = ToolLanguage.Japanese;
            s.RestoreDefaults = true;
            Check(s.Resets == 1 && s.ToggleLabel == "F6" && s.UndoLabel == "Ctrl+Z" &&
                s.Language == ToolLanguage.Automatic && m.activeLocaleId == "pt-BR", "Restore defaults");
            Verify("pt-BR");
            s.Unregister();
            Check(!s.ToggleAction.shouldBeEnabled && !s.UndoAction.shouldBeEnabled && s.Removed, "Unregister actions");
            Check(m.Sources.Count == 0 && m.Listeners == 0 && s.LabelsJson == "", "Dispose locale hooks");
            var restored = new ModSettings(null) { Language = ToolLanguage.Polish };
            restored.RegisterKeyBindings();
            restored.ToggleKey = new ProxyBinding("<Keyboard>/P", new Modifier("Alt"));
            restored.UndoKey = default;
            restored.Initialize();
            Check(restored.ToggleAction.Binding.path == "<Keyboard>/P" && restored.ToggleLabel == "Alt+P",
                  "Restore a custom key before startup");
            Check(!restored.UndoAction.Binding.isSet && restored.UndoLabel == "", "Keep a removed shortcut unbound");
            VerifyRestored(restored);
            void VerifyRestored(ModSettings saved) {
                Check(m.Menu["option.Language"] == "Język" &&
                    JsonConvert.DeserializeObject<Dictionary<string,string>>(saved.LabelsJson)["locale"] == "pl-PL",
                    "Stored override before initialization");
            }
            restored.Unregister();
            return checks;
        }
    }
}
'@
Add-Type -TypeDefinition "namespace SettingsChecks {`n$imports`n$sources`n$fixture`n}"
$count = [SettingsChecks.BakaDontJaywalk.SettingsTest]::Run((Join-Path $PSScriptRoot '../src/Localization'))
Write-Output "$count verificações de idioma, menu e atalhos passaram."
