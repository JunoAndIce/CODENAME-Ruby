using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools/Ruby/Convert Materials To Toon: switches the project's URP Lit materials to Ruby/Toon, in place, so every
/// scene and prefab that uses them changes with no scene edits. Models' materials are embedded in their FBX files, so
/// each is first extracted to a Materials folder beside its model and remapped through the importer; placed instances
/// pick the extracted one up on reimport. Models with no materials of their own (the props, walls and pistol render
/// with URP's default Lit) have nothing to extract; the level builder gives those a toon prop material as it places
/// them. Safe to run again: what is already toon is skipped and reported.
/// Nothing under Assets/Kevin Iglesias is touched (the officers wear Assets/Materials/Enemy.mat, not the pack's).
/// </summary>
public static class ToonConverterMenu
{
    private static readonly string[] MaterialFolders = { "Assets/Materials", "Assets/Scenes" };
    private const string ModelFolder = "Assets/Models";
    private const string RubyModelFolder = "Assets/Models/School Girl";

    // Rim on the bodies, for reading Ruby and the officers from above; walls and props keep it off.
    private static readonly string[] RimMaterials = { "Assets/Materials/Player.mat", "Assets/Materials/Enemy.mat" };
    private const float CharacterRimWidth = 0.3f;

    // Bullets glow above everything round them, so a bullet reads over any floor in any band.
    private const string BulletMaterial = "Assets/Materials/Bullet.mat";
    private const float BulletGlow = 2f;

    [MenuItem("Tools/Ruby/Convert Materials To Toon")]
    public static void Run()
    {
        Shader toon = Shader.Find(ToonConversion.ToonShaderName);
        if (toon == null)
        {
            Debug.LogError($"Toon conversion: shader {ToonConversion.ToonShaderName} not found, so nothing was converted.");
            return;
        }

        StringBuilder report = new("Toon conversion report\n");
        int failures = 0;

        List<string> paths = AssetDatabase.FindAssets("t:Material", MaterialFolders).Select(AssetDatabase.GUIDToAssetPath).ToList();
        paths.AddRange(ExtractModelMaterials(report, ref failures));

        int converted = 0, skipped = 0;
        foreach (string path in paths.Distinct())
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) continue;
            try
            {
                ToonConversion.Verdict verdict = ToonConversion.Judge(material);
                if (verdict != ToonConversion.Verdict.Convert)
                {
                    report.AppendLine($"  skipped ({verdict}): {path}");
                    skipped++;
                    continue;
                }
                ToonConversion.Convert(material, toon);
                EditorUtility.SetDirty(material);
                report.AppendLine($"  converted: {path}");
                converted++;
            }
            catch (System.Exception e)
            {
                Debug.LogError($"Toon conversion: {path} failed: {e.Message}");
                failures++;
            }
        }

        // Ruby's transparent material (the converter leaves it on Lit) gets no rim: only her toon materials do.
        IEnumerable<string> rubyToon = paths.Where(p => p.StartsWith(RubyModelFolder)
            && AssetDatabase.LoadAssetAtPath<Material>(p) is Material m && m.shader == toon);
        foreach (string path in RimMaterials.Concat(rubyToon).Distinct())
            Tune(path, toon, report, ref failures, m => m.SetFloat("_RimWidth", CharacterRimWidth), "rim on");
        Tune(BulletMaterial, toon, report, ref failures, m =>
        {
            Color glow = m.GetColor("_BaseColor") * BulletGlow;
            glow.a = 1f;
            m.SetColor("_EmissionColor", glow);
        }, "glow");

        AssetDatabase.SaveAssets();
        report.Insert(0, $"{converted} converted, {skipped} skipped, {failures} failed. ");
        if (failures > 0) Debug.LogWarning(report.ToString());
        else Debug.Log(report.ToString());
    }

    /// <summary>Extracts each model's embedded materials not yet remapped; returns the extracted materials' paths.</summary>
    private static List<string> ExtractModelMaterials(StringBuilder report, ref int failures)
    {
        List<string> extracted = new();
        foreach (string modelPath in AssetDatabase.FindAssets("t:Model", new[] { ModelFolder }).Select(AssetDatabase.GUIDToAssetPath))
        {
            if (AssetImporter.GetAtPath(modelPath) is not ModelImporter importer)
            {
                Debug.LogWarning($"Toon conversion: {modelPath} has no model importer, so its materials weren't extracted.");
                failures++;
                continue;
            }

            // Materials extracted on an earlier run are remapped and no longer sub-assets, so list them from the map.
            Dictionary<AssetImporter.SourceAssetIdentifier, Object> remapped = importer.GetExternalObjectMap();
            extracted.AddRange(remapped.Values.OfType<Material>().Select(AssetDatabase.GetAssetPath));
            string folder = Path.Combine(Path.GetDirectoryName(modelPath)!, "Materials").Replace('\\', '/');
            bool changed = false;
            foreach (Material embedded in AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>())
            {
                AssetImporter.SourceAssetIdentifier id = new(embedded);
                if (remapped.TryGetValue(id, out Object existing) && existing != null) continue;
                if (!AssetDatabase.IsValidFolder(folder))
                    AssetDatabase.CreateFolder(Path.GetDirectoryName(folder)!.Replace('\\', '/'), "Materials");
                string target = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{Sanitise(embedded.name)}.mat");
                string error = AssetDatabase.ExtractAsset(embedded, target);
                if (!string.IsNullOrEmpty(error))
                {
                    Debug.LogError($"Toon conversion: couldn't extract {embedded.name} from {modelPath}: {error}");
                    failures++;
                    continue;
                }
                report.AppendLine($"  extracted: {modelPath} → {target}");
                extracted.Add(target);
                changed = true;
            }
            if (!changed) continue;
            AssetDatabase.WriteImportSettingsIfDirty(modelPath);
            AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceUpdate);
        }
        return extracted;
    }

    private static void Tune(string path, Shader toon, StringBuilder report, ref int failures, System.Action<Material> tune, string what)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null || material.shader != toon)
        {
            Debug.LogWarning($"Toon conversion: {path} {(material == null ? "is missing" : "isn't on " + ToonConversion.ToonShaderName)}, so its {what} wasn't set.");
            failures++;
            return;
        }
        tune(material);
        EditorUtility.SetDirty(material);
        report.AppendLine($"  {what}: {path}");
    }

    private static string Sanitise(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }
}
