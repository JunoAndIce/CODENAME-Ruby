using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>One thing the level editor can place: its id in a plan, the name it goes by, and its prefab.</summary>
[Serializable]
public class CatalogEntry
{
    [Tooltip("What a plan calls it. Changing it orphans every item already placed under the old id.")]
    public string Id;
    public string Name;
    public string Category;
    public GameObject Prefab;
    [Tooltip("Degrees added to a placed item's yaw, so that a yaw of 0 means the same way round for every entry (the table prefab runs along Z).")]
    public float YawOffset;
    [Tooltip("How high above its foot small things can stand on it, in metres. 0 when nothing can.")]
    public float TopHeight;
    [Tooltip("Placed over something with a top, it stands on it. Only for things with no collider: one would join the body of what it stands on.")]
    public bool Small;

    /// <summary>Whether it goes on top of furniture rather than through it.</summary>
    public bool StandsOnThings => Small && TopHeight <= 0f && Prefab != null && LevelCatalog.Describe(Prefab).heft == ItemHeft.Decor;
}

/// <summary>How a placed thing behaves: Fixed stays put, Loose can be shoved and grabbed, Decor has no collider and stops nothing.</summary>
public enum ItemHeft { Fixed, Loose, Decor }

/// <summary>
/// The things the level editor can place. A new one is a new entry, never code. Tools > Ruby > Level Editor > Make Missing
/// Catalog Prefabs fills in what the builder can make and leaves every other entry alone.
/// </summary>
public sealed class LevelCatalog : ScriptableObject
{
    public List<CatalogEntry> Entries = new();

    // Asked for on every repaint, once for each item in the level.
    private static readonly Dictionary<GameObject, Bounds> _footprints = new();

    // An edited or reimported prefab can be a different size.
    [InitializeOnLoadMethod]
    private static void ForgetFootprintsWhenAssetsChange() => EditorApplication.projectChanged += _footprints.Clear;

    // Later, because the prefabs may not be loaded yet while the catalog itself is loading.
    private void OnValidate() => EditorApplication.delayCall += WarnOfSmallThingsThatCannotStand;

    // The tick would otherwise do nothing, and nothing would say so.
    private void WarnOfSmallThingsThatCannotStand()
    {
        if (this == null) return;
        foreach (CatalogEntry entry in Entries)
        {
            if (!entry.Small || entry.Prefab == null || entry.StandsOnThings) continue;
            string why = entry.TopHeight > 0f ? "it has a top of its own" : "its prefab has a collider";
            Debug.LogWarning($"{entry.Name} is ticked Small in {name}, but {why}, so it is placed on the floor and never on furniture.", this);
        }
    }

    /// <summary>The entry with this id, or null when there is none.</summary>
    public CatalogEntry Find(string id) => Entries.Find(entry => entry.Id == id);

    /// <summary>How a prefab will behave once placed, read off its parts, and its weight class when it is loose.</summary>
    public static (ItemHeft heft, string weight) Describe(GameObject prefab)
    {
        if (prefab.GetComponentInChildren<Collider>(true) == null) return (ItemHeft.Decor, "");
        Rigidbody body = prefab.GetComponentInChildren<Rigidbody>(true);
        if (body == null) return (ItemHeft.Fixed, "");
        // A kinematic body is what an Immovable weight makes, and nothing shoves or drags one.
        ItemHeft heft = body.isKinematic ? ItemHeft.Fixed : ItemHeft.Loose;
        Weight weight = prefab.GetComponentInChildren<Weight>(true);
        if (weight == null) return (heft, "no weight class");
        SerializedProperty weightClass = new SerializedObject(weight).FindProperty("_class");
        return (heft, weightClass.enumDisplayNames[weightClass.enumValueIndex]);
    }

    /// <summary>
    /// The box around everything the prefab draws, measured from its pivot and turned and scaled as the prefab is. From
    /// each renderer's local bounds, because a prefab asset isn't in a scene to have world ones.
    /// </summary>
    public static Bounds Footprint(GameObject prefab)
    {
        if (_footprints.TryGetValue(prefab, out Bounds known)) return known;
        Bounds? around = null;
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            Bounds local = renderer.localBounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 side = new((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                Vector3 point = renderer.transform.TransformPoint(local.center + Vector3.Scale(local.extents, side)) - prefab.transform.position;
                if (around is Bounds so)
                {
                    so.Encapsulate(point);
                    around = so;
                }
                else around = new Bounds(point, Vector3.zero);
            }
        }
        return _footprints[prefab] = around ?? new Bounds(Vector3.zero, Vector3.zero);
    }
}
