using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RavenfieldRus
{
    [BepInPlugin(PluginId, "Ravenfield-Rus", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginId = "ru.ravenfield.localization";
        private static Plugin instance;
        private TranslationCatalog catalog;
        private UiTextContexts contexts;
        private CyrillicFonts fonts;
        private Harmony harmony;
        private ConfigEntry<bool> localizationEnabled;
        private ConfigEntry<bool> logMissing;
        private readonly ConditionalWeakTable<Component, TextState> sources =
            new ConditionalWeakTable<Component, TextState>();
        private readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);
        private string missingPath;
        private float nextScan;
        private bool reportedError;
        private int translatedCount;
        private bool applyingDisplay;

        private sealed class TextState
        {
            public string Original;
            public string Displayed;
        }

        private void Awake()
        {
            localizationEnabled = Config.Bind("Localization", "Enabled", true, "Translate the user interface into Russian.");
            logMissing = Config.Bind("Localization", "LogMissing", false,
                "Record untranslated visible strings for improving the dictionary.");
            missingPath = Path.Combine(Paths.ConfigPath, "Ravenfield-Rus.missing.tsv");
            if (!localizationEnabled.Value)
                return;

            try
            {
                string directory = Path.GetDirectoryName(Info.Location);
                catalog = new TranslationCatalog(directory, message => Logger.LogWarning(message));
                contexts = new UiTextContexts(RefreshLabel);
                fonts = new CyrillicFonts(message => Logger.LogInfo(message));
                harmony = new Harmony(PluginId);
                instance = this;
                InstallPatches();
                SceneManager.sceneLoaded += OnSceneLoaded;
                Logger.LogInfo("Ravenfield-Rus: " + catalog.EntryCount + " translations, "
                    + catalog.PatternCount + " dynamic patterns loaded.");
            }
            catch (Exception error)
            {
                Logger.LogError("Ravenfield-Rus initialization failed: " + error);
                if (harmony != null)
                    harmony.UnpatchSelf();
                instance = null;
                catalog = null;
            }
        }

        private void InstallPatches()
        {
            var prefix = new HarmonyMethod(typeof(Plugin), nameof(TranslateTextPrefix));
            harmony.Patch(AccessTools.PropertySetter(typeof(Text), "text"), prefix: prefix);
            harmony.Patch(AccessTools.PropertySetter(typeof(TMP_Text), "text"), prefix: prefix);

            foreach (MethodInfo method in typeof(TMP_Text).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] parameters = method.GetParameters();
                if (method.Name == "SetText" && parameters.Length > 0 && parameters[0].ParameterType == typeof(string))
                {
                    try
                    {
                        harmony.Patch(method, prefix: prefix);
                    }
                    catch (Exception error)
                    {
                        Logger.LogWarning("Could not patch TMP SetText overload: " + error.Message);
                    }
                }
            }

            InstallDialogPatches();
            InstallContextPatches();

            // Several game controls read visible labels for save names, filtering and map editing.
            // They must continue to receive the original, untranslated values.
            var readers = new Dictionary<string, string[]>
            {
                { "ButtonFakeDropdown", new[] { "GetLabelText" } },
                { "PointerEventDropdown", new[] { "GetLabelText" } },
                { "WeaponPicker", new[] { "IsRightSlotType" } },
                { "LoadContentDialog", new[] { "AppendError" } },
                { "SaveConfigurationPage", new[] { "OnConfigDDChanged", "SetupForDelete" } },
                { "Options", new[] { "Awake" } },
                { "MapEditor.UIExtensions", new[] { "GetObjectText" } }
            };
            var transpiler = new HarmonyMethod(typeof(Plugin), nameof(PreserveOriginalReads));
            foreach (var reader in readers)
            {
                Type type = AccessTools.TypeByName(reader.Key);
                if (type == null)
                    continue;
                foreach (string methodName in reader.Value)
                {
                    MethodInfo method = AccessTools.Method(type, methodName);
                    if (method == null)
                        continue;
                    try
                    {
                        harmony.Patch(method, transpiler: transpiler);
                    }
                    catch (Exception error)
                    {
                        Logger.LogWarning("Could not preserve source text in " + type.Name + "." + methodName
                            + ": " + error.Message);
                    }
                }
            }
        }

        private void InstallContextPatches()
        {
            var owners = new Dictionary<string, string[]>
            {
                { "InstantActionConfigMenu", new[] { "Awake", "SelectMap", "SetupGameConfigurationPaths", "UpdateTeamTextsAndColors" } },
                { "TeamConfig", new[] { "OnEnable", "SetupTeamConfigPaths" } },
                { "SaveConfigurationPage", new[] { "SetupConfigsDD" } },
                { "CampaignMenu", new[] { "PopulateConfigFields" } },
                { "MutatorConfigurationMenu", new[] { "SetMutator" } },
                { "UIPickerBase", new[] { "SetupPickerFilters" } },
                { "MapEditor.LoadMapUI", new[] { "BuildMapList" } },
                { "MapEditor.SaveMapUI", new[] { "BuildMapList" } }
            };
            foreach (var owner in owners)
                PatchContextMethods(owner.Key, owner.Value, nameof(PrepareOwnerPrefix));

            PatchContextMethods("PickerEntryObject", new[] { "SetTitleAndImage" }, nameof(PreserveEntryPrefix));
            PatchContextMethods("MutatorEntryObject", new[] { "SetTitleAndImage" }, nameof(PreserveEntryPrefix));
            PatchContextMethods("CustomMapEntry", new[] { "SetTitle" }, nameof(PreserveEntryPrefix));
            PatchContextMethods("MapEditor.ListView", new[] { "Add" }, null, nameof(PreserveMapListItemPostfix));

            foreach (string type in new[] { "ButtonFakeDropdown", "PointerEventDropdown" })
            {
                PatchContextMethods(type, new[] { "SetLabelText" }, nameof(PrepareCaptionPrefix));
                PatchContextMethods(type, new[] { "AddOptions", "AddOption", "RemoveOption" }, null, nameof(SynchronizeOptionsPostfix));
            }
            PatchContextMethods("NestedButtonDropdown", new[] { "AddOptions" }, null, nameof(SynchronizeOptionsPostfix));
            PatchContextMethods("TMPro.TMP_Dropdown", new[] { "RefreshShownValue" }, nameof(PrepareTmpCaptionPrefix));
            PatchContextMethods("TMPro.TMP_Dropdown", new[] { "AddItem" }, null, nameof(PrepareTmpItemPostfix));
        }

        private void PatchContextMethods(string typeName, string[] names, string prefix, string postfix = null)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null)
                return;
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (Array.IndexOf(names, method.Name) < 0)
                    continue;
                try
                {
                    harmony.Patch(method,
                        prefix: prefix == null ? null : new HarmonyMethod(typeof(Plugin), prefix),
                        postfix: postfix == null ? null : new HarmonyMethod(typeof(Plugin), postfix));
                }
                catch (Exception error)
                {
                    Logger.LogWarning("Could not configure localization context for " + typeName + "." + method.Name + ": " + error.Message);
                }
            }
        }

        private static void PrepareOwnerPrefix(Component __instance, MethodBase __originalMethod)
        {
            ConfigureContext(context => context.PrepareOwner(__instance, __originalMethod.Name));
        }

        private static void PreserveEntryPrefix(Component __instance)
        {
            ConfigureContext(context => context.PreserveEntryTitle(__instance));
        }

        private static void PreserveMapListItemPostfix(Component __instance, Button __result)
        {
            ConfigureContext(context => context.PreserveMapListItem(__instance, __result));
        }

        private static void PrepareCaptionPrefix(Component __instance, int __0)
        {
            ConfigureContext(context => context.PrepareCaption(__instance, __0));
        }

        private static void SynchronizeOptionsPostfix(Component __instance)
        {
            ConfigureContext(context => context.SynchronizeOptions(__instance));
        }

        private static void PrepareTmpCaptionPrefix(TMP_Dropdown __instance)
        {
            ConfigureContext(context => context.PrepareCaption(__instance, __instance.value));
        }

        private static void PrepareTmpItemPostfix(TMP_Dropdown __instance, TMP_Dropdown.OptionData __0, object __result)
        {
            ConfigureContext(context => context.PrepareTmpItem(__instance, __0, __result));
        }

        private static void ConfigureContext(Action<UiTextContexts> configure)
        {
            if (instance == null || instance.contexts == null)
                return;
            try
            {
                configure(instance.contexts);
            }
            catch (Exception error)
            {
                instance.ReportError(error);
            }
        }
        private void InstallDialogPatches()
        {
            try
            {
                Type dialogPlayer = AccessTools.TypeByName("DialogPlayerBase");
                Type dialogCanvas = AccessTools.TypeByName("Ravenfield.Dialog.DialogCanvas");
                if (dialogPlayer != null)
                    harmony.Patch(AccessTools.Method(dialogPlayer, "StartPrinting"),
                        prefix: new HarmonyMethod(typeof(Plugin), nameof(TranslatePrintingPrefix)));
                if (dialogCanvas != null)
                    harmony.Patch(AccessTools.Method(dialogCanvas, "FormatLineText"),
                        prefix: new HarmonyMethod(typeof(Plugin), nameof(TranslateDialogFormatPrefix)));
            }
            catch (Exception error)
            {
                Logger.LogWarning("Could not patch dialogue printing: " + error.Message);
            }
        }

        private static void TranslatePrintingPrefix(Text __0, ref string __1)
        {
            TranslateDialog(__0, ref __1);
        }

        private static void TranslateDialogFormatPrefix(ref string __0, Text __1)
        {
            TranslateDialog(__1, ref __0);
        }

        private static void TranslateDialog(Text label, ref string text)
        {
            if (instance == null || instance.catalog == null)
                return;
            try
            {
                text = instance.catalog.Translate(text);
                if (label && TranslationCatalog.HasCyrillic(text))
                    instance.fonts.Ensure(label);
            }
            catch (Exception error)
            {
                instance.ReportError(error);
            }
        }

        private static IEnumerable<CodeInstruction> PreserveOriginalReads(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo legacyGetter = AccessTools.PropertyGetter(typeof(Text), "text");
            MethodInfo tmpGetter = AccessTools.PropertyGetter(typeof(TMP_Text), "text");
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(legacyGetter) || instruction.Calls(tmpGetter))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = instruction.operand.Equals(legacyGetter)
                        ? AccessTools.Method(typeof(Plugin), nameof(ReadLegacyOriginal))
                        : AccessTools.Method(typeof(Plugin), nameof(ReadTmpOriginal));
                }
                yield return instruction;
            }
        }

        public static string ReadLegacyOriginal(Text label)
        {
            string current = label.text;
            return instance != null ? instance.GetOriginal(label, current) : current;
        }

        public static string ReadTmpOriginal(TMP_Text label)
        {
            string current = label.text;
            return instance != null ? instance.GetOriginal(label, current) : current;
        }

        private string GetOriginal(Component label, string current)
        {
            TextState state;
            if (sources.TryGetValue(label, out state) && string.Equals(current, state.Displayed, StringComparison.Ordinal))
                return state.Original;
            return current;
        }

        private static void TranslateTextPrefix(Component __instance, ref string __0)
        {
            if (instance == null || instance.catalog == null || instance.applyingDisplay)
                return;
            try
            {
                __0 = instance.Localize(__instance, __0, true);
            }
            catch (Exception error)
            {
                instance.ReportError(error);
            }
        }

        private static bool IsUserInput(Component label)
        {
            var legacy = label.GetComponentInParent<InputField>(true);
            if (legacy && legacy.textComponent == label)
                return true;
            var tmp = label.GetComponentInParent<TMP_InputField>(true);
            return tmp && tmp.textComponent == label;
        }

        private string Localize(Component label, string source, bool fromGameSetter = false)
        {
            if (!label || !label.gameObject.scene.IsValid())
                return source;
            if (string.IsNullOrEmpty(source)
                || (!TranslationCatalog.HasLatin(source) && !TranslationCatalog.HasCyrillic(source))
                || IsUserInput(label))
            {
                sources.Remove(label);
                if (TranslationCatalog.HasCyrillic(source))
                    fonts.Ensure(label);
                return source;
            }

            string original = fromGameSetter ? source : GetOriginal(label, source);
            string translated = contexts.Translate(label, original, catalog);
            if (TranslationCatalog.HasCyrillic(translated))
                fonts.Ensure(label);

            if (!string.Equals(translated, original, StringComparison.Ordinal))
            {
                CyrillicFonts.FitShortLabel(label, original, translated);
                TextState state = sources.GetValue(label, key => new TextState());
                if (!string.Equals(state.Displayed, translated, StringComparison.Ordinal)
                    || !string.Equals(state.Original, original, StringComparison.Ordinal))
                    translatedCount++;
                state.Original = original;
                state.Displayed = translated;
            }
            else
            {
                sources.Remove(label);
                if (logMissing.Value && label.gameObject.activeInHierarchy && contexts.ShouldLogMissing(label)
                    && TranslationCatalog.HasLatin(original))
                    RecordMissing(original);
            }
            return translated;
        }

        private void RefreshLabel(Component label)
        {
            if (!label)
                return;
            string current;
            if (label is Text legacy)
                current = legacy.text;
            else if (label is TMP_Text tmp)
                current = tmp.text;
            else
                return;

            string translated = Localize(label, current);
            if (string.Equals(current, translated, StringComparison.Ordinal))
                return;
            applyingDisplay = true;
            try
            {
                if (label is Text text)
                    text.text = translated;
                else
                    ((TMP_Text)label).text = translated;
            }
            finally
            {
                applyingDisplay = false;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            nextScan = 0;
        }

        private void Update()
        {
            if (catalog == null || Time.unscaledTime < nextScan)
                return;
            nextScan = Time.unscaledTime + 1f;
            try
            {
                foreach (Text label in UnityEngine.Object.FindObjectsOfType<Text>(true))
                    RefreshLabel(label);

                foreach (TMP_Text label in UnityEngine.Object.FindObjectsOfType<TMP_Text>(true))
                {
                    RefreshLabel(label);

                    if (label.GetComponentInParent<TMP_Dropdown>(true))
                        fonts.RecoverDropdownLabel(label);
                }

                foreach (TMP_Dropdown dropdown in UnityEngine.Object.FindObjectsOfType<TMP_Dropdown>())
                    fonts.RecoverDropdownLabel(dropdown.captionText);
            }
            catch (Exception error)
            {
                ReportError(error);
            }
        }

        private void RecordMissing(string source)
        {
            if (source.Length < 3 || source.Length > 2000 || missing.Count >= 2500
                || !TranslationCatalog.HasLatin(source) || TranslationCatalog.HasCyrillic(source)
                || !missing.Add(source))
                return;
            try
            {
                File.AppendAllText(missingPath, TranslationCatalog.Escape(source) + "\t" + Environment.NewLine,
                    new System.Text.UTF8Encoding(false));
            }
            catch (IOException error)
            {
                Logger.LogWarning("Could not write untranslated strings: " + error.Message);
            }
        }

        private void ReportError(Exception error)
        {
            if (reportedError)
                return;
            reportedError = true;
            Logger.LogWarning("Ravenfield-Rus text update failed: " + error);
        }

        private void OnDestroy()
        {
            if (instance != this)
                return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (harmony != null)
                harmony.UnpatchSelf();
            Logger.LogInfo("Ravenfield-Rus: " + translatedCount + " label updates translated.");
            instance = null;
        }
    }
}

