using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RavenfieldRus
{
    internal sealed class CyrillicFonts
    {
        private const string RussianAlphabet = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";
        private static readonly string[] MaterialFloats =
        {
            "_FaceDilate", "_OutlineWidth", "_OutlineSoftness",
            "_UnderlayOffsetX", "_UnderlayOffsetY", "_UnderlayDilate", "_UnderlaySoftness"
        };
        private static readonly string[] MaterialColors = { "_FaceColor", "_OutlineColor", "_UnderlayColor" };

        private Font systemFont;
        private bool triedSystemFont;
        private readonly Action<string> log;
        private readonly Dictionary<TMP_FontAsset, TMP_FontAsset> replacements =
            new Dictionary<TMP_FontAsset, TMP_FontAsset>();
        private readonly Dictionary<TMP_FontAsset, Dictionary<Material, Material>> materials =
            new Dictionary<TMP_FontAsset, Dictionary<Material, Material>>();
        private readonly HashSet<TMP_FontAsset> prepared = new HashSet<TMP_FontAsset>();
        private readonly Dictionary<Font, bool> russianSupport = new Dictionary<Font, bool>();
        private readonly ConditionalWeakTable<TMP_Text, Text> dropdownLabels =
            new ConditionalWeakTable<TMP_Text, Text>();

        internal CyrillicFonts(Action<string> log = null)
        {
            this.log = log;
        }

        private bool SupportsRussian(Font font)
        {
            if (!font)
                return false;
            bool supported;
            if (russianSupport.TryGetValue(font, out supported))
                return supported;
            supported = true;
            foreach (char letter in RussianAlphabet)
            {
                if (!font.HasCharacter(letter))
                {
                    supported = false;
                    break;
                }
            }
            russianSupport[font] = supported;
            return supported;
        }

        private Font GetSystemFont()
        {
            if (triedSystemFont)
                return systemFont;
            triedSystemFont = true;
            systemFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Roboto", "Arial", "Segoe UI", "Tahoma", "DejaVu Sans" }, 18);
            if (systemFont)
                systemFont.hideFlags = HideFlags.HideAndDontSave;
            return systemFont;
        }

        private Font GetSourceFont(TMP_FontAsset asset)
        {
            if (asset)
            {
                if (asset.sourceFontFile && asset.sourceFontFile.dynamic && SupportsRussian(asset.sourceFontFile))
                    return asset.sourceFontFile;
                string expected = asset.name;
                int suffix = expected.IndexOf(" SDF", StringComparison.OrdinalIgnoreCase);
                if (suffix >= 0)
                    expected = expected.Substring(0, suffix);
                Font[] loaded = Resources.FindObjectsOfTypeAll<Font>();
                foreach (Font font in loaded)
                    if (string.Equals(font.name, expected, StringComparison.OrdinalIgnoreCase)
                        && font.dynamic && SupportsRussian(font))
                        return font;

                string family = asset.faceInfo.familyName;
                string style = asset.faceInfo.styleName;
                foreach (Font font in loaded)
                    if (string.Equals(font.name, family + "-" + style, StringComparison.OrdinalIgnoreCase)
                        && font.dynamic && SupportsRussian(font))
                        return font;
            }
            return GetSystemFont();
        }

        private TMP_FontAsset PrepareFont(TMP_FontAsset original)
        {
            if (!original)
                return null;
            TMP_FontAsset existing;
            if (replacements.TryGetValue(original, out existing))
                return existing;
            if (prepared.Contains(original))
                return original;

            // Keep an existing complete atlas. Dynamic replacement atlases are
            // populated by TextMeshPro when the text is rendered.
            if (original.atlasPopulationMode == AtlasPopulationMode.Dynamic
                && original.HasCharacters(RussianAlphabet))
            {
                prepared.Add(original);
                return original;
            }

            Font source = GetSourceFont(original);
            if (!source)
                return null;
            TMP_FontAsset replacement = TMP_FontAsset.CreateFontAsset(source);
            if (!replacement)
                return null;

            replacement.name = original.name + " (Ravenfield-Rus)";
            replacement.hideFlags = HideFlags.HideAndDontSave;
            replacement.isMultiAtlasTexturesEnabled = true;
            replacement.normalStyle = original.normalStyle;
            replacement.boldStyle = original.boldStyle;
            replacement.normalSpacingOffset = original.normalSpacingOffset;
            replacement.boldSpacing = original.boldSpacing;
            replacement.italicStyle = original.italicStyle;
            replacement.tabSize = original.tabSize;
            replacements[original] = replacement;
            prepared.Add(replacement);
            log?.Invoke("Cyrillic font: " + original.name + " -> " + source.name);

            TMP_FontWeightPair[] originalWeights = original.fontWeightTable;
            TMP_FontWeightPair[] weights = replacement.fontWeightTable;
            if (originalWeights != null && weights != null)
            {
                for (int i = 0; i < Math.Min(originalWeights.Length, weights.Length); i++)
                {
                    if (originalWeights[i].regularTypeface)
                        weights[i].regularTypeface = PrepareFont(originalWeights[i].regularTypeface);
                    if (originalWeights[i].italicTypeface)
                        weights[i].italicTypeface = PrepareFont(originalWeights[i].italicTypeface);
                }
            }

            if (original.fallbackFontAssetTable != null)
                replacement.fallbackFontAssetTable = new List<TMP_FontAsset>(original.fallbackFontAssetTable);
            return replacement;
        }

        private Material PrepareMaterial(TMP_FontAsset replacement, Material original)
        {
            if (!original)
                return replacement.material;

            Dictionary<Material, Material> presets;
            if (!materials.TryGetValue(replacement, out presets))
            {
                presets = new Dictionary<Material, Material>();
                materials.Add(replacement, presets);
            }
            Material material;
            if (presets.TryGetValue(original, out material))
                return material;

            material = new Material(replacement.material) { hideFlags = HideFlags.HideAndDontSave };
            foreach (string property in MaterialFloats)
                if (original.HasProperty(property) && material.HasProperty(property))
                    material.SetFloat(property, original.GetFloat(property));
            foreach (string property in MaterialColors)
                if (original.HasProperty(property) && material.HasProperty(property))
                    material.SetColor(property, original.GetColor(property));
            foreach (string keyword in new[] { "OUTLINE_ON", "UNDERLAY_ON", "UNDERLAY_INNER" })
                if (original.IsKeywordEnabled(keyword))
                    material.EnableKeyword(keyword);
            presets.Add(original, material);
            return material;
        }

        internal void Ensure(Component label)
        {
            if (label is Text legacy)
            {
                Font original = legacy.font;
                if (!SupportsRussian(original))
                {
                    Font replacement = GetSystemFont();
                    if (replacement)
                        legacy.font = replacement;
                }
            }
            else if (label is TMP_Text tmp)
            {
                TMP_FontAsset original = tmp.font;
                if (!original || prepared.Contains(original))
                    return;

                Material originalMaterial = tmp.fontSharedMaterial;
                TMP_FontAsset replacement = PrepareFont(original);
                if (replacement && replacement != original)
                {
                    tmp.font = replacement;
                    tmp.fontSharedMaterial = PrepareMaterial(replacement, originalMaterial);
                }
            }
        }

        internal void RecoverDropdownLabel(TMP_Text label)
        {
            if (!label || !label.isActiveAndEnabled)
                return;

            Text backup;
            bool hasBackup = dropdownLabels.TryGetValue(label, out backup) && backup;
            if (!TranslationCatalog.HasCyrillic(label.text))
            {
                if (hasBackup)
                    backup.enabled = false;
                return;
            }

            if (label.textInfo.characterCount == 0)
            {
                Ensure(label);
                label.ForceMeshUpdate(false, true);
            }
            bool needsBackup = label.textInfo.characterCount == 0;
            if (!needsBackup && !hasBackup)
                return;

            if (!hasBackup)
            {
                Font font = GetSourceFont(label.font);
                if (!font)
                    return;
                var child = new GameObject("Ravenfield-Rus label", typeof(RectTransform), typeof(Text));
                child.transform.SetParent(label.transform, false);
                var rect = (RectTransform)child.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                backup = child.GetComponent<Text>();
                backup.font = font;
                backup.raycastTarget = false;
                backup.supportRichText = true;
                backup.resizeTextForBestFit = true;
                dropdownLabels.Remove(label);
                dropdownLabels.Add(label, backup);
            }

            backup.enabled = needsBackup;
            if (!needsBackup)
                return;
            backup.color = label.color;
            bool bold = (label.fontStyle & FontStyles.Bold) != 0 || label.fontWeight >= FontWeight.Bold;
            bool italic = (label.fontStyle & FontStyles.Italic) != 0;
            backup.fontStyle = bold ? (italic ? FontStyle.BoldAndItalic : FontStyle.Bold)
                : (italic ? FontStyle.Italic : FontStyle.Normal);
            backup.fontSize = Mathf.Max(10, Mathf.RoundToInt(label.fontSize));
            backup.resizeTextMaxSize = backup.fontSize;
            backup.resizeTextMinSize = Mathf.Max(8, Mathf.FloorToInt(backup.fontSize * 0.6f));
            switch (label.horizontalAlignment)
            {
                case HorizontalAlignmentOptions.Left: backup.alignment = TextAnchor.MiddleLeft; break;
                case HorizontalAlignmentOptions.Right: backup.alignment = TextAnchor.MiddleRight; break;
                default: backup.alignment = TextAnchor.MiddleCenter; break;
            }
            string text = label.text;
            if ((label.fontStyle & FontStyles.UpperCase) != 0)
                text = text.ToUpperInvariant();
            else if ((label.fontStyle & FontStyles.LowerCase) != 0)
                text = text.ToLowerInvariant();
            if (backup.text != text)
                backup.text = text;
        }

        internal static void FitShortLabel(Component label, string original, string translated)
        {
            if (original.Length > 36 || translated.Length < original.Length + 3
                || original.IndexOf('\n') >= 0 || translated.IndexOf('\n') >= 0)
                return;
            if (label is TMP_Text tmp && !tmp.enableAutoSizing)
            {
                float size = tmp.fontSize;
                tmp.fontSizeMax = size;
                tmp.fontSizeMin = Mathf.Max(8f, size * 0.6f);
                if (original.IndexOf(' ') < 0)
                    tmp.enableWordWrapping = false;
                tmp.enableAutoSizing = true;
            }
            else if (label is Text legacy && !legacy.resizeTextForBestFit)
            {
                legacy.resizeTextMaxSize = legacy.fontSize;
                legacy.resizeTextMinSize = Mathf.Max(8, Mathf.FloorToInt(legacy.fontSize * 0.6f));
                legacy.resizeTextForBestFit = true;
            }
        }
    }
}

