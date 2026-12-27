using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The test precinct's look: ordinary station surfaces (plaster, tile, steel) under a low neutral base light, and each
/// room's own coloured lights on top, so the colour comes from the light and never from the walls. Everything it puts
/// in the scene is an asset to tune in the Inspector: the materials in Assets/Materials/Station, the colour grading in
/// Assets/Settings/StationProfile, and one lighting prefab a room in Assets/Prefabs/Station.
///
/// Runs at the end of a build, and from Tools > Ruby > Dress Test Precinct on the open scene, which keeps hand edits to
/// the level. Running it again is safe: surfaces that no longer wear the Wall prefab's material are left as they are,
/// and so is a lighting prefab that is already in the scene.
/// </summary>
public static partial class PoliceStationBuilder
{
    private const string StationMaterialFolder = "Assets/Materials/Station";
    private const string StationProfilePath = "Assets/Settings/StationProfile.asset";
    private const string LobbyLightingPath = "Assets/Prefabs/Station/Lobby Lighting.prefab";
    private const string LookTitle = "Dress Test Precinct";

    [MenuItem("Tools/Ruby/Dress Test Precinct")]
    public static void DressTestPrecinct()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning($"{LookTitle}: leave Play mode first, or the change is lost with it.");
            return;
        }
        GameObject root = GameObject.Find("Test Precinct");
        if (root == null)
        {
            Debug.LogError($"{LookTitle}: the open scene has no \"Test Precinct\" object, so nothing was changed. Open TestPrecinct.unity first.");
            return;
        }
        PrecinctLights(root.transform);
        EditorSceneManager.MarkSceneDirty(root.scene);
    }

    /// <summary>
    /// Station surfaces and colour grading on a built precinct. `lightingPath` is the room-lighting prefab to add, or
    /// null for a level with none of its own yet: each is built in one level's scene coordinates, so the test
    /// precinct's lobby lights would land in the wrong rooms anywhere else.
    /// </summary>
    private static void DressPrecinct(Transform root, string title, string lightingPath)
    {
        bool missing = false;
        VolumeProfile profile = LookAsset<VolumeProfile>(title, StationProfilePath, ref missing);
        GameObject lighting = lightingPath != null ? LookAsset<GameObject>(title, lightingPath, ref missing) : null;
        int dressed = missing ? -1 : DressSurfaces(root, title);
        if (dressed < 0)
        {
            Debug.LogError($"{title}: the precinct keeps its old surfaces and room lights until those assets are back.");
            return;
        }

        // Built in scene coordinates, so it goes in at the origin.
        if (lighting != null && root.Find(lighting.name) == null) PrefabUtility.InstantiatePrefab(lighting, root);

        int volumes = 0;
        foreach (Volume volume in Object.FindObjectsByType<Volume>())
        {
            if (!volume.isGlobal) continue;
            volume.sharedProfile = profile;
            volumes++;
        }
        if (volumes == 0) Debug.LogWarning($"{title}: the scene has no global Volume, so it has no colour grading or bloom.");
        Debug.Log($"{title}: {dressed} surfaces changed. " + (lighting != null
            ? "Only the lobby has its own lights so far." : "No room has its own lights yet, only the shared base light."));
    }

    /// <summary>
    /// Station surfaces on everything under `root` still wearing the Wall prefab's material, and on its floor and benches.
    /// How many changed, or -1, with an error, when a material is missing.
    /// </summary>
    private static int DressSurfaces(Transform root, string title)
    {
        bool missing = false;
        Material Station(string name) => LookAsset<Material>(title, $"{StationMaterialFolder}/{name}.mat", ref missing);

        Material wall = Station("StationWall"), floor = Station("StationFloor"), steel = Station("StationSteel");
        Material counter = Station("LobbyCounter"), bench = Station("LobbyBench");
        GameObject wallPrefab = LookAsset<GameObject>(title, WallPath, ref missing);
        if (missing) return -1;

        // The builder makes walls, pillars and blocks from the Wall prefab, so its material marks a surface still undressed.
        Material undressed = wallPrefab.GetComponentInChildren<Renderer>().sharedMaterial;
        int dressed = 0;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            string group = renderer.transform.parent.name;
            Material material = null;
            if (renderer.name == "Floor Inside") material = floor;
            else if (group.StartsWith("Lobby Bench")) material = bench;
            else if (renderer.sharedMaterial == undressed)
                material = renderer.name == "Front Counter" ? counter
                    : group == "Fixtures" && !renderer.name.StartsWith("Pillar") ? steel
                    : wall;
            if (material == null || renderer.sharedMaterial == material) continue;
            renderer.sharedMaterial = material;
            dressed++;
        }
        return dressed;
    }

    private static T LookAsset<T>(string title, string path, ref bool missing) where T : Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null) return asset;
        Debug.LogError($"{title}: {path} is missing.");
        missing = true;
        return null;
    }
}
