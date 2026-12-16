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
/// pick the extracted one up on reimport, and prefabs that held an embedded material directly are repointed at it.
/// Models with no materials of their own (the props, walls and pistol render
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
            List<Material> embedded = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>()
                .Where(m => !(remapped.TryGetValue(new AssetImporter.SourceAssetIdentifier(m), out Object e) && e != null))
                .ToList();
            if (embedded.Count == 0) continue;

            List<string> scenes = ScenesUsing(modelPath, embedded);
            if (scenes.Count > 0)
            {
                Debug.LogError($"Toon conversion: {modelPath}'s materials weren't extracted, because {string.Join(", ", scenes)} "
                    + "reference them directly and would lose them. Assign other materials in those scenes, then convert again.");
                failures++;
                continue;
            }

            // A prefab that points straight at an embedded material (an unpacked model, as Ruby's Red prefab is) loses
            // it once it leaves the model: ExtractAsset doesn't carry references across. Note those slots first.
            List<PrefabSlots> slots = RecordEmbeddedSlots(modelPath, embedded);

            Dictionary<string, Material> byName = new();
            foreach (Material material in embedded)
            {
                if (!AssetDatabase.IsValidFolder(folder))
                    AssetDatabase.CreateFolder(Path.GetDirectoryName(folder)!.Replace('\\', '/'), "Materials");
                string target = $"{folder}/{Sanitise(material.name)}.mat";
                string name = material.name;

                // Extracted on an earlier run whose remap was since lost (a reverted .meta): remap to that file, which
                // keeps its toon settings, rather than extract a second copy beside it.
                if (AssetDatabase.LoadMainAssetAtPath(target) is Object occupant)
                {
                    if (occupant is not Material existing)
                    {
                        Debug.LogError($"Toon conversion: {target} exists and isn't a material, so {name} from {modelPath} wasn't extracted.");
                        failures++;
                        continue;
                    }
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(material), existing);
                    EditorUtility.SetDirty(importer);
                    report.AppendLine($"  remapped to the existing {target}: {modelPath} {name}");
                }
                else
                {
                    string error = AssetDatabase.ExtractAsset(material, target);
                    if (!string.IsNullOrEmpty(error))
                    {
                        Debug.LogError($"Toon conversion: couldn't extract {name} from {modelPath}: {error}");
                        failures++;
                        continue;
                    }
                    report.AppendLine($"  extracted: {modelPath} → {target}");
                }
                extracted.Add(target);
                byName[name] = null;
            }
            AssetDatabase.WriteImportSettingsIfDirty(modelPath);
            AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceUpdate);

            foreach (KeyValuePair<AssetImporter.SourceAssetIdentifier, Object> pair in importer.GetExternalObjectMap())
                if (pair.Value is Material m && byName.ContainsKey(pair.Key.name)) byName[pair.Key.name] = m;
            RepointSlots(slots, byName, report, ref failures);
        }
        return extracted;
    }

    /// <summary>One prefab's renderer slots that hold one of a model's embedded materials, by the material's name.</summary>
    private sealed class PrefabSlots
    {
        public string Path;
        public readonly List<(int renderer, int slot, string material)> Slots = new();
    }

    private static List<PrefabSlots> RecordEmbeddedSlots(string modelPath, List<Material> embedded)
    {
        HashSet<Material> set = new(embedded);
        List<PrefabSlots> found = new();
        foreach (string path in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath))
        {
            if (!AssetDatabase.GetDependencies(path, false).Contains(modelPath)) continue;
            GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) continue;
            PrefabSlots record = new() { Path = path };
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] materials = renderers[r].sharedMaterials;
                for (int s = 0; s < materials.Length; s++)
                    if (materials[s] != null && set.Contains(materials[s])) record.Slots.Add((r, s, materials[s].name));
            }
            if (record.Slots.Count > 0) found.Add(record);
        }
        return found;
    }

    /// <summary>Points the recorded slots that went missing at the extracted materials. Slots a prefab only inherits from
    /// the model resolve through the remap by themselves and are left alone, so no needless overrides appear.</summary>
    private static void RepointSlots(List<PrefabSlots> prefabs, Dictionary<string, Material> byName, StringBuilder report, ref int failures)
    {
        foreach (PrefabSlots prefab in prefabs)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefab.Path);
            try
            {
                Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
                int repointed = 0, unresolved = 0;
                foreach (IGrouping<int, (int renderer, int slot, string material)> group in prefab.Slots.GroupBy(s => s.renderer))
                {
                    if (group.Key >= renderers.Length) { unresolved += group.Count(); continue; }
                    Material[] materials = renderers[group.Key].sharedMaterials;
                    bool dirty = false;
                    foreach ((int _, int slot, string name) in group)
                    {
                        if (slot >= materials.Length || materials[slot] != null) continue;
                        if (byName.TryGetValue(name, out Material replacement) && replacement != null)
                        {
                            materials[slot] = replacement;
                            dirty = true;
                            repointed++;
                        }
                        else unresolved++;
                    }
                    if (dirty) renderers[group.Key].sharedMaterials = materials;
                }
                if (repointed > 0) PrefabUtility.SaveAsPrefabAsset(root, prefab.Path);
                report.AppendLine($"  repointed {repointed} material slots in {prefab.Path}");
                if (unresolved > 0)
                {
                    Debug.LogError($"Toon conversion: {unresolved} material slots in {prefab.Path} lost their embedded material and couldn't be repointed; they render magenta until assigned.");
                    failures++;
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }

    /// <summary>The scenes that hold one of a model's embedded materials directly. The converter doesn't open scenes to
    /// repoint them, so a model any scene names this way is left unextracted rather than turn those references magenta.</summary>
    private static List<string> ScenesUsing(string modelPath, List<Material> embedded)
    {
        string guid = AssetDatabase.AssetPathToGUID(modelPath);
        List<long> ids = new();
        foreach (Material material in embedded)
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string _, out long id)) ids.Add(id);
        List<string> scenes = new();
        foreach (string path in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath))
        {
            if (path.StartsWith("Assets/_Recovery")) continue;
            string text = File.ReadAllText(path);
            if (ids.Any(id => ToonConversion.HoldsReference(text, id, guid))) scenes.Add(path);
        }
        return scenes;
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
