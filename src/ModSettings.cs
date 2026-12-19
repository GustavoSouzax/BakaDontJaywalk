using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;
using UnityEngine.InputSystem;

namespace BakaDontJaywalk
{
    [FileLocation(StorageName)]
    [SettingsUIGroupOrder(General, Shortcuts)]
    [SettingsUIShowGroupName(General, Shortcuts)]
    [SettingsUIKeyboardAction(ToggleName, Game.Input.ActionType.Button, rebindOptions: RebindOptions.All,
        modifierOptions: ModifierOptions.Allow, canBeEmpty: true,
        usages: new[] { Usages.kDefaultUsage, Usages.kToolUsage })]
    [SettingsUIKeyboardAction(UndoName, Game.Input.ActionType.Button, rebindOptions: RebindOptions.All,
        modifierOptions: ModifierOptions.Allow, canBeEmpty: true, usages: new[] { Usages.kToolUsage })]
    public sealed class ModSettings : ModSetting
    {
        internal const string StorageName = "BakaDontJaywalk";
        internal const string General = "General", Shortcuts = "Shortcuts";
        internal const string ToggleName = "ToggleTool", UndoName = "UndoEdit";
        private ProxyBinding toggle, undo;
        private string toggleLabel, undoLabel;
        private ModLocalization localization;
        private ToolLanguage language;

        public ModSettings(IMod mod) : base(mod) { }

        [SettingsUISection(General)]
        public ToolLanguage Language
        {
            get => language;
            set
            {
                if (language == value) return;
                language = ModLocalization.IsSupported(value) ? value : ToolLanguage.Automatic;
                localization?.Refresh();
            }
        }

        [SettingsUISection(Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.F6, ToggleName)]
        public ProxyBinding ToggleKey
        {
            get => toggle;
            set { toggle = value; toggleLabel = null; }
        }

        [SettingsUISection(Shortcuts)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Z, UndoName, ctrl: true)]
        public ProxyBinding UndoKey
        {
            get => undo;
            set { undo = value; undoLabel = null; }
        }

        [SettingsUISection(Shortcuts)]
        [SettingsUIButton]
        public bool RestoreDefaults { set => SetDefaults(); }

        public override void SetDefaults()
        {
            Language = ToolLanguage.Automatic;
            // The native method also applies and saves the reset bindings.
            if (keyBindingRegistered) ResetKeyBindings();
        }

        internal ProxyAction ToggleAction { get; private set; }
        internal ProxyAction UndoAction { get; private set; }
        internal string LabelsJson => localization?.LabelsJson ?? "";
        internal string ToggleLabel => toggleLabel ??= FormatKey(toggle);
        internal string UndoLabel => undoLabel ??= FormatKey(undo);

        internal void Initialize()
        {
            // Registration creates the defaults. LoadSettings may then supply
            // different bindings, including an intentionally empty shortcut.
            ApplyKeyBindings();
            localization = new ModLocalization(this);
            ToggleAction = GetAction(ToggleName);
            UndoAction = GetAction(UndoName);
            ToggleAction.shouldBeEnabled = true;
            SetUndoEnabled(false);
        }

        internal void SetUndoEnabled(bool active)
        {
            if (UndoAction != null) UndoAction.shouldBeEnabled = active;
        }

        internal void Unregister()
        {
            if (ToggleAction != null) ToggleAction.shouldBeEnabled = false;
            SetUndoEnabled(false);
            UnregisterInOptionsUI();
            localization?.Dispose();
            localization = null;
        }

        private static string FormatKey(ProxyBinding binding)
        {
            if (!binding.isSet) return "";
            var parts = new List<string>();
            foreach (var modifier in binding.modifiers)
                if (!string.IsNullOrEmpty(modifier.m_Path)) parts.Add(KeyName(modifier.m_Path));
            parts.Add(KeyName(binding.path));
            return string.Join("+", parts);
        }

        private static string KeyName(string path) => InputControlPath.ToHumanReadableString(path,
            InputControlPath.HumanReadableStringOptions.OmitDevice |
            InputControlPath.HumanReadableStringOptions.UseShortNames);
    }
}
