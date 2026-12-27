using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// The level editor's catalog: every prop a floor plan can hold as a prefab, made by the same helpers that build it into a
/// scene. Each stands on its pivot, but for the desk, which keeps the Table prefab's own. Running the menu again remakes
/// the prefabs in place, keeping their GUIDs and so every level that uses them, and leaves entries added by hand alone.
/// </summary>
public static partial class PoliceStationBuilder
{
    private const string CatalogFolder = "Assets/Prefabs/Level";
    private const string CatalogMaterials = CatalogFolder + "/Materials";
    internal const string CatalogPath = CatalogFolder + "/LevelCatalog.asset";

    /// <summary>One catalog row: an existing prefab, or how to build one under a workshop object (null when it can't be).</summary>
    private readonly struct Recipe
    {
        public readonly string Id, Name, Category, Existing;
        public readonly Func<Transform, GameObject> Make;
        public readonly float YawOffset;

        public Recipe(string id, string name, string category, string existing, float yawOffset = 0f)
            : this(id, name, category, existing, null, yawOffset) { }
        public Recipe(string id, string name, string category, Func<Transform, GameObject> make, float yawOffset = 0f)
            : this(id, name, category, null, make, yawOffset) { }
        private Recipe(string id, string name, string category, string existing, Func<Transform, GameObject> make, float yawOffset)
        {
            Id = id; Name = name; Category = category; Existing = existing; Make = make; YawOffset = yawOffset;
        }
    }

    [MenuItem("Tools/Ruby/Level Editor/Make Catalog Prefabs")]
    public static void MakeCatalogPrefabs()
    {
        _layout = new Layout { Title = "Make Catalog Prefabs" };
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning($"{_layout.Title}: leave Play mode first.");
            return;
        }
        if (!LoadPrefabs()) return;
        _crateTemplate = null;
        _prop = ToonMaterial("Prop", PropColor, CatalogMaterials);

        List<CatalogEntry> made = new();
        List<string> failed = new();
        // A scene of its own, so the open level isn't touched.
        Scene workshop = EditorSceneManager.NewPreviewScene();
        try
        {
            foreach (Recipe recipe in Recipes())
            {
                GameObject prefab = recipe.Existing != null
                    ? AssetDatabase.LoadAssetAtPath<GameObject>(recipe.Existing) : MakePrefab(recipe, workshop);
                if (prefab == null)
                {
                    failed.Add(recipe.Existing != null ? $"{recipe.Name} (no {recipe.Existing})" : recipe.Name);
                    continue;
                }
                made.Add(new CatalogEntry { Id = recipe.Id, Name = recipe.Name, Category = recipe.Category, Prefab = prefab, YawOffset = recipe.YawOffset });
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(workshop);
            // The next build makes its own, in its own level's folder.
            _prop = null;
        }

        LevelCatalog catalog = AssetDatabase.LoadAssetAtPath<LevelCatalog>(CatalogPath);
        if (catalog == null)
        {
            EnsureFolder(CatalogFolder);
            catalog = ScriptableObject.CreateInstance<LevelCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
        }
        foreach (CatalogEntry entry in made)
        {
            int at = catalog.Entries.FindIndex(e => e.Id == entry.Id);
            if (at >= 0) catalog.Entries[at] = entry;
            else catalog.Entries.Add(entry);
        }
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();

        if (failed.Count > 0)
            Debug.LogError($"{_layout.Title}: couldn't make {string.Join(", ", failed)}, so the catalog has no new prefab for them. The lines above say what was missing.");
        Debug.Log($"{_layout.Title}: {made.Count} entries made or updated, {catalog.Entries.Count} in {CatalogPath}.", catalog);
    }

    private static GameObject MakePrefab(Recipe recipe, Scene workshop)
    {
        Transform bench = new GameObject("Workshop").transform;
        SceneManager.MoveGameObjectToScene(bench.gameObject, workshop);
        try
        {
            GameObject built = recipe.Make(bench);
            if (built == null) return null;
            built.name = recipe.Name;
            MarkFixtures(bench);
            return PrefabUtility.SaveAsPrefabAsset(built, $"{CatalogFolder}/{recipe.Name}.prefab");
        }
        finally
        {
            Object.DestroyImmediate(bench.gameObject);
        }
    }

    private static IEnumerable<Recipe> Recipes()
    {
        foreach (var crate in Crates) yield return new Recipe(crate.Key, crate.Value.Label, "Crates", crate.Value.Prefab);

        // The Table prefab is four metres long and runs along Z until it's turned.
        yield return new Recipe("table", "Table", "Furniture", TablePath, 90f);
        yield return new Recipe("desk", "Desk", "Furniture", bench =>
        {
            GameObject desk = Prop(_table, bench, "Desk", 0f, 0f, 0f);
            SetWeight(desk, Heft.Large);
            return desk;
        }, 90f);
        yield return new Recipe("chair", "Chair", "Furniture", bench => Loose(Model(Stool, bench, "Chair", 0f, 0f, Long.Any, 0f, heft: Heft.Tiny)));
        yield return new Recipe("bench", "Lobby Bench", "Furniture", bench =>
            Wearing(Loose(Model(Bench, bench, "Lobby Bench", 0f, 0f, Long.X, 2.4f, heft: Heft.Medium)), "LobbyBench"));

        yield return new Recipe("counter", "Front Counter", "Fixtures", bench => Standing(bench, new Vector3(6f, 1.1f, 0.8f), "LobbyCounter"));
        yield return new Recipe("turnstile", "Turnstile", "Fixtures", bench => Standing(bench, new Vector3(0.4f, 1f, 1.2f), "StationSteel"));
        yield return new Recipe("vending", "Vending Machine", "Fixtures", bench => Standing(bench, new Vector3(1f, 2f, 0.8f), "StationSteel"));
        yield return new Recipe("eblocker", "E-Blocker Cabinet", "Fixtures", bench => Standing(bench, new Vector3(1f, 2f, 0.4f), "StationSteel"));
        yield return new Recipe("scanner", "Scanner Arch", "Fixtures", bench =>
        {
            ScannerArch(bench, "Scanner Arch", new PlanProp(), turned: false);
            return Wearing(bench.GetChild(0).gameObject, "StationSteel");
        });
        yield return new Recipe("pillar", "Pillar", "Fixtures", bench =>
        {
            Transform holder = Group(bench, "Pillar");
            Pillar(holder, Vector2.zero);
            // Without its node the whip can't anchor to it, which Pillar has already said.
            return holder.GetComponentsInChildren<Component>().Any(c => c.GetType().Name == "GrappleNode") ? Wearing(holder.gameObject, "StationWall") : null;
        });
        yield return new Recipe("kiosk", "Kiosk", "Fixtures", bench => Model(Terminal, bench, "Kiosk", 0f, 0f, Long.X, 0f, solid: true));
        yield return new Recipe("photowall", "Photo Wall", "Decor", bench =>
        {
            // At eye height with no collider: a picture is nothing to walk round.
            GameObject photos = Standing(bench, new Vector3(3f, 1.2f, 0.2f), "StationSteel");
            if (photos == null) return null;
            Object.DestroyImmediate(photos.GetComponentInChildren<Collider>());
            photos.transform.GetChild(0).localPosition += Vector3.up * 1.2f;
            return photos;
        });

        yield return new Recipe("planter", "Planter", "Loose", bench => StandIn(bench, "Planter", new Vector3(0.8f, 0.9f, 0.8f), Heft.Small, new Color(0.36f, 0.52f, 0.38f)));
        yield return new Recipe("cooler", "Water Cooler", "Loose", bench => StandIn(bench, "Water Cooler", new Vector3(0.5f, 1.3f, 0.5f), Heft.Small, new Color(0.55f, 0.72f, 0.82f)));
        yield return new Recipe("extinguisher", "Fire Extinguisher", "Loose", bench => StandIn(bench, "Fire Extinguisher", new Vector3(0.3f, 0.6f, 0.3f), Heft.Tiny, PropColor));
    }

    /// <summary>A fixed box `size` big, in a holder on the floor, so the prefab's pivot is where it stands and its scale is 1.</summary>
    private static GameObject Standing(Transform bench, Vector3 size, string material)
    {
        Transform holder = Group(bench, "Holder");
        Block(holder, "Body", -size.x / 2f, -size.z / 2f, size.x / 2f, size.z / 2f, size.y);
        return Wearing(holder.gameObject, material);
    }

    private static GameObject StandIn(Transform bench, string name, Vector3 size, Heft heft, Color color)
    {
        Material material = ToonMaterial(name, color, CatalogMaterials);
        if (material == null) return null;
        LooseBox(bench, name, 0f, 0f, size, heft, material);
        return Loose(bench.GetChild(0).gameObject);
    }

    /// <summary>The prop if it came out loose, or null: MakeGrabbable leaves one fixed when it has no crate to copy from, and has said so.</summary>
    private static GameObject Loose(GameObject prop) => prop != null && prop.TryGetComponent(out Rigidbody _) ? prop : null;

    /// <summary>The prop with every surface in a station material, or null with an error when that material is missing.</summary>
    private static GameObject Wearing(GameObject prop, string materialName)
    {
        if (prop == null) return null;
        string path = $"{StationMaterialFolder}/{materialName}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Debug.LogError($"{_layout.Title}: {path} is missing, so {prop.name} wasn't made.");
            return null;
        }
        foreach (Renderer renderer in prop.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial = material;
        return prop;
    }
}
