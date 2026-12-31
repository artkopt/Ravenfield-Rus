using System;
using System.Collections.Generic;
using System.IO;
using Lua;
using Ravenfield.Mutator.Configuration;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class RavenfieldRusWorkshopBuilder
{
    private const string AssetRoot = "Assets/RavenfieldRus";
    private const string BundleName = "ravenfield-rus.rfc";

    public static void Export()
    {
        try
        {
            ExportBundle();
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            EditorApplication.Exit(1);
            return;
        }

        EditorApplication.Exit(0);
    }

    private static void ExportBundle()
    {
        string output = Environment.GetEnvironmentVariable("RAVENFIELD_RUS_WORKSHOP_OUTPUT");
        if (string.IsNullOrEmpty(output))
            throw new InvalidOperationException("Set RAVENFIELD_RUS_WORKSHOP_OUTPUT.");
        Directory.CreateDirectory(output);

        Font font = AssetDatabase.LoadAssetAtPath<Font>(AssetRoot + "/NotoSans-Regular.ttf");
        TextAsset script = AssetDatabase.LoadAssetAtPath<TextAsset>(AssetRoot + "/RavenfieldRus.txt");
        if (!font || !script)
            throw new InvalidOperationException("Missing the generated RavenScript or Cyrillic font.");
        if (!font.HasCharacter('Я') || !font.HasCharacter('ё'))
            throw new InvalidOperationException("The selected font does not support Cyrillic.");

        GameObject center = CreateLabel("LabelCenter", TextAnchor.MiddleCenter, font);
        GameObject left = CreateLabel("LabelLeft", TextAnchor.MiddleLeft, font);
        GameObject right = CreateLabel("LabelRight", TextAnchor.MiddleRight, font);
        Texture2D icon = CreateIcon();

        var mutator = new GameObject("Ravenfield-Rus Localization");
        var behaviour = mutator.AddComponent<ScriptedBehaviour>();
        behaviour.source = script;
        behaviour.behaviour = "RavenfieldRus";
        behaviour.targets = new[]
        {
            new NamedTarget { name = "labelCenter", value = center },
            new NamedTarget { name = "labelLeft", value = left },
            new NamedTarget { name = "labelRight", value = right }
        };
        GameObject mutatorPrefab = SavePrefab(mutator, "Localization.prefab");

        var content = new GameObject("Ravenfield-Rus");
        var mod = content.AddComponent<MutatorContentMod>();
        mod.mutators = new List<MutatorEntry>
        {
            new MutatorEntry
            {
                name = "Ravenfield-Rus",
                description = "Русификатор интерфейса во время матча. Поддержка кириллицы и динамических надписей.",
                menuImage = icon,
                mutatorPrefab = mutatorPrefab,
                configuration = new MutatorConfiguration()
            }
        };
        string contentPath = AssetRoot + "/Ravenfield-Rus.prefab";
        SavePrefab(content, "Ravenfield-Rus.prefab");
        AssetDatabase.SaveAssets();

        var build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = new[] { contentPath }
        };
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(output, new[] { build },
            BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        string bundlePath = Path.Combine(output, BundleName);
        if (!manifest || !File.Exists(bundlePath))
            throw new InvalidOperationException("Unity did not create the Workshop bundle.");

        // Verify the exact bundle that the game will load.
        AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
        if (!bundle)
            throw new InvalidOperationException("Failed to reopen the built bundle.");
        try
        {
            GameObject root = bundle.LoadAsset<GameObject>(contentPath);
            MutatorContentMod embedded = root ? root.GetComponent<MutatorContentMod>() : null;
            if (!embedded || embedded.mutators.Count != 1)
                throw new InvalidOperationException("The bundle has no registered localization mutator.");
            ScriptedBehaviour embeddedScript = embedded.mutators[0].mutatorPrefab.GetComponent<ScriptedBehaviour>();
            if (!embeddedScript || !embeddedScript.source || embeddedScript.targets.Length != 3)
                throw new InvalidOperationException("The bundle has incomplete script or typography assets.");
            foreach (NamedTarget target in embeddedScript.targets)
            {
                GameObject prefab = target.value as GameObject;
                Text label = prefab ? prefab.GetComponent<Text>() : null;
                if (!label || !label.font || !label.font.HasCharacter('Я') || !label.font.HasCharacter('ё'))
                    throw new InvalidOperationException("Bundled label has no Cyrillic font: " + target.name);
            }
            Debug.Log("Ravenfield-Rus RFC verified: " + bundlePath);
        }
        finally
        {
            bundle.Unload(true);
        }
    }

    private static GameObject CreateLabel(string name, TextAnchor alignment, Font font)
    {
        var label = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(LayoutElement));
        var rect = (RectTransform)label.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var text = label.GetComponent<Text>();
        text.font = font;
        text.text = "";
        text.color = Color.white;
        text.fontSize = 24;
        text.alignment = alignment;
        text.supportRichText = true;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 8;
        text.resizeTextMaxSize = 24;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        label.GetComponent<LayoutElement>().ignoreLayout = true;
        return SavePrefab(label, name + ".prefab");
    }

    private static Texture2D CreateIcon()
    {
        const int size = 96;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var colors = new[] { new Color32(220, 30, 45, 255), new Color32(0, 57, 166, 255), new Color32(255, 255, 255, 255) };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                texture.SetPixel(x, y, colors[y / 32]);
        texture.Apply();
        string path = AssetRoot + "/RavenfieldRus-icon.png";
        File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static GameObject SavePrefab(GameObject gameObject, string filename)
    {
        try
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(gameObject, AssetRoot + "/" + filename);
            if (!prefab)
                throw new InvalidOperationException("Failed to create " + filename);
            return prefab;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }
}
