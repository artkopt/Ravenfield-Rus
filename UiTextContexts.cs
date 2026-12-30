using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RavenfieldRus
{
    internal sealed class UiTextContexts
    {
        internal enum TextPolicy
        {
            Translate,
            Preserve,
            TeamName,
            GameLength
        }

        private enum DropdownKind
        {
            GamePresets,
            TeamPresets,
            SavePresets,
            CampaignPresets,
            PlayerTeam,
            GameLength,
            ModNames
        }

        private sealed class LabelContext
        {
            internal TextPolicy Policy;
        }

        private sealed class DropdownContext
        {
            internal DropdownKind Kind;
            internal Component Owner;
        }

        private readonly ConditionalWeakTable<Component, LabelContext> labels =
            new ConditionalWeakTable<Component, LabelContext>();
        private readonly ConditionalWeakTable<Component, DropdownContext> dropdowns =
            new ConditionalWeakTable<Component, DropdownContext>();
        private readonly ConditionalWeakTable<Component, object> mapLists =
            new ConditionalWeakTable<Component, object>();
        private readonly Action<Component> refresh;

        internal UiTextContexts(Action<Component> refresh)
        {
            this.refresh = refresh;
        }

        internal string Translate(Component label, string source, TranslationCatalog catalog)
        {
            LabelContext context;
            if (!labels.TryGetValue(label, out context))
                return catalog.Translate(source);

            switch (context.Policy)
            {
                case TextPolicy.Preserve: return source;
                case TextPolicy.TeamName: return catalog.TranslateTeamName(source);
                case TextPolicy.GameLength:
                    if (string.Equals(source.Trim(), "Normal", StringComparison.OrdinalIgnoreCase))
                        return TranslationCatalog.MatchCase(source, "Обычная");
                    break;
            }
            return catalog.Translate(source);
        }

        internal bool ShouldLogMissing(Component label)
        {
            LabelContext context;
            return !labels.TryGetValue(label, out context)
                || (context.Policy != TextPolicy.Preserve && context.Policy != TextPolicy.TeamName);
        }

        private void Mark(Component label, TextPolicy policy, bool refreshNow = false)
        {
            if (!label)
                return;
            labels.GetValue(label, key => new LabelContext()).Policy = policy;
            if (refreshNow)
                refresh(label);
        }

        private static object ReadField(Component owner, string name)
        {
            return owner ? AccessTools.Field(owner.GetType(), name)?.GetValue(owner) : null;
        }

        private static Component ReadComponent(Component owner, string name)
        {
            return ReadField(owner, name) as Component;
        }

        private void RegisterDropdown(Component owner, string field, DropdownKind kind)
        {
            Component dropdown = ReadComponent(owner, field);
            if (!dropdown)
                return;
            DropdownContext existing;
            if (dropdowns.TryGetValue(dropdown, out existing))
                return;
            DropdownContext context = dropdowns.GetValue(dropdown, key => new DropdownContext());
            context.Kind = kind;
            context.Owner = owner;
            if (dropdown is TMP_Dropdown tmp)
                Mark(tmp.captionText, PolicyForOption(context, tmp.value, GetOptionText(tmp, tmp.value)));
            else if (kind != DropdownKind.ModNames)
                Mark(ReadComponent(dropdown, "label"), TextPolicy.Translate);
        }

        internal void PrepareOwner(Component owner, string method)
        {
            switch (owner.GetType().Name)
            {
                case "InstantActionConfigMenu":
                    Mark(ReadComponent(owner, "mapName"), TextPolicy.Preserve);
                    RegisterDropdown(owner, "loadedGameConfigsDD", DropdownKind.GamePresets);
                    RegisterDropdown(owner, "gameLengthDD", DropdownKind.GameLength);
                    RegisterDropdown(owner, "playerTeamDD", DropdownKind.PlayerTeam);
                    break;
                case "TeamConfig":
                    RegisterDropdown(owner, "loadedTeamConfigsDD", DropdownKind.TeamPresets);
                    break;
                case "CampaignMenu":
                    RegisterDropdown(owner, "gameConfigsDD", DropdownKind.CampaignPresets);
                    break;
                case "SaveConfigurationPage":
                    RegisterDropdown(owner, "savedConfigsDD", DropdownKind.SavePresets);
                    break;
                case "MutatorConfigurationMenu":
                    Mark(ReadComponent(owner, "title"), TextPolicy.Preserve);
                    break;
                case "LoadMapUI":
                case "SaveMapUI":
                    Component list = ReadComponent(owner, "mapList");
                    if (list)
                        mapLists.GetValue(list, key => new object());
                    break;
                case "UIPickerBase":
                    RegisterDropdown(owner, "modDD", DropdownKind.ModNames);
                    break;
            }

            // Picker subclasses inherit UIPickerBase's filter dropdown.
            if (method == "SetupPickerFilters")
                RegisterDropdown(owner, "modDD", DropdownKind.ModNames);
        }

        internal void PreserveEntryTitle(Component entry)
        {
            string type = entry.GetType().Name;
            if (type == "MapEntryObject" || type == "MutatorEntryObject")
                Mark(ReadComponent(entry, "titleComp"), TextPolicy.Preserve);
            if (type == "MutatorEntryObject")
                Mark(ReadComponent(entry, "descriptionComp"), TextPolicy.Preserve);
            if (type == "CustomMapEntry")
            {
                foreach (Text text in entry.GetComponentsInChildren<Text>(true))
                    Mark(text, TextPolicy.Preserve);
                foreach (TMP_Text text in entry.GetComponentsInChildren<TMP_Text>(true))
                    Mark(text, TextPolicy.Preserve);
            }
        }

        internal void PreserveMapListItem(Component list, Button button)
        {
            object marker;
            if (!button || !mapLists.TryGetValue(list, out marker))
                return;
            foreach (Text text in button.GetComponentsInChildren<Text>(true))
                Mark(text, TextPolicy.Preserve, true);
            foreach (TMP_Text text in button.GetComponentsInChildren<TMP_Text>(true))
                Mark(text, TextPolicy.Preserve, true);
        }

        private static string GetOptionText(TMP_Dropdown dropdown, int index)
        {
            return index >= 0 && index < dropdown.options.Count ? dropdown.options[index].text : string.Empty;
        }

        private static TextPolicy PolicyForOption(DropdownContext context, int index, string source)
        {
            switch (context.Kind)
            {
                case DropdownKind.GamePresets:
                case DropdownKind.TeamPresets:
                    if (index == 0)
                        return TextPolicy.Translate;
                    string field = context.Kind == DropdownKind.TeamPresets ? "teamConfigurationPaths" : "gameConfigurationPaths";
                    var files = ReadField(context.Owner, field) as ICollection;
                    if (files != null && index > files.Count)
                        return TextPolicy.Translate;
                    if (context.Kind == DropdownKind.TeamPresets &&
                        (string.Equals(source, "Eagle", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(source, "Raven", StringComparison.OrdinalIgnoreCase)))
                        return TextPolicy.Translate;
                    return TextPolicy.Preserve;
                case DropdownKind.SavePresets:
                case DropdownKind.CampaignPresets:
                    return index == 0 ? TextPolicy.Translate : TextPolicy.Preserve;
                case DropdownKind.PlayerTeam:
                    if ((index == 0 && string.Equals(source, "Eagle", StringComparison.OrdinalIgnoreCase))
                        || (index == 1 && string.Equals(source, "Raven", StringComparison.OrdinalIgnoreCase))
                        || (index == 2 && string.Equals(source, "Spectator", StringComparison.OrdinalIgnoreCase)))
                        return TextPolicy.TeamName;
                    return TextPolicy.Preserve;
                case DropdownKind.GameLength:
                    return TextPolicy.GameLength;
                case DropdownKind.ModNames:
                    return string.Equals(source, "OFFICIAL", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(source, "UNKNOWN MOD", StringComparison.OrdinalIgnoreCase)
                        ? TextPolicy.Translate : TextPolicy.Preserve;
                default:
                    return TextPolicy.Translate;
            }
        }

        internal void PrepareCaption(Component dropdown, int index)
        {
            DropdownContext context;
            if (!dropdowns.TryGetValue(dropdown, out context))
                return;
            if (dropdown is TMP_Dropdown tmp)
            {
                Mark(tmp.captionText, PolicyForOption(context, index, GetOptionText(tmp, index)));
                return;
            }
            var options = context.Kind == DropdownKind.ModNames ? null : ReadField(dropdown, "options") as IList;
            if (options != null && index >= 0 && index < options.Count)
                Mark(ReadComponent(dropdown, "label"), PolicyForOption(context, index, options[index] as string));
        }

        internal void SynchronizeOptions(Component dropdown)
        {
            DropdownContext context;
            if (!dropdowns.TryGetValue(dropdown, out context))
                return;

            var buttons = ReadField(dropdown, "optionButtons") as IList;
            if (buttons == null)
                return;
            var options = context.Kind == DropdownKind.ModNames ? null : ReadField(dropdown, "options") as IList;
            for (int index = 0; index < buttons.Count; index++)
            {
                var button = buttons[index] as Component;
                if (!button)
                    continue;
                TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
                if (!label)
                    continue;
                string source = options != null && index < options.Count ? options[index] as string : null;
                if (source == null)
                    source = Plugin.ReadTmpOriginal(label);
                Mark(label, PolicyForOption(context, index, source), true);
            }
        }

        internal void PrepareTmpItem(TMP_Dropdown dropdown, TMP_Dropdown.OptionData data, object item)
        {
            DropdownContext context;
            if (item == null || !dropdowns.TryGetValue(dropdown, out context))
                return;
            TMP_Text label = AccessTools.Property(item.GetType(), "text")?.GetValue(item, null) as TMP_Text;
            Mark(label, PolicyForOption(context, dropdown.options.IndexOf(data), data.text), true);
        }
    }
}

