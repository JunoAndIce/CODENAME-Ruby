using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>What the drawing modes can place, for the Level panel: the kinds of wall, opening, enemy and marker, and the catalog.</summary>
internal static class LevelPalette
{
    private const float ItemsHeight = 190f;

    private static string _filter = "";
    private static Vector2 _scroll;
    // Reading a prefab's parts for every entry on every repaint is slow.
    private static readonly Dictionary<GameObject, string> _tooltips = new();

    [InitializeOnLoadMethod]
    private static void ForgetTooltipsWhenAssetsChange() => EditorApplication.projectChanged += _tooltips.Clear;

    public static void Draw(LevelMode mode)
    {
        switch (mode)
        {
            case LevelMode.Select: return;
            case LevelMode.Room:
                Hint("Drag a room. With one selected, Shift-drag adds to it and Alt-drag cuts it.");
                break;
            case LevelMode.Wall:
                LevelPlacing.Wall = Kinds(LevelPlacing.Wall);
                Hint("Drag along a wall to paint it, or over open floor to build one.");
                break;
            case LevelMode.Opening:
                LevelPlacing.Opening = Kinds(LevelPlacing.Opening);
                Hint("Click a wall, or drag along it to size the opening. To remove one, click it, then press Backspace.");
                break;
            case LevelMode.Item:
                Items();
                Hint("Click to place. R turns it, F mirrors it.");
                break;
            case LevelMode.Enemy:
                LevelPlacing.Enemy = Kinds(LevelPlacing.Enemy);
                EditorGUILayout.LabelField("Gun", "pistol");
                Hint("Click to place, and drag to face them. With one selected, Shift+click adds to their route and Backspace takes the last point back.");
                break;
            case LevelMode.Marker:
                LevelPlacing.Marker = Kinds(LevelPlacing.Marker);
                Hint("Click to place, and drag to face it. A level has one of each, so placing it again moves it.");
                break;
            case LevelMode.Ask:
                Hint("Click the floor to hear a sound from there, or to see who a fight there pulls in. Click an enemy for a fight they start. The answer is in the Level AI panel.");
                break;
        }
        EditorGUILayout.Space(4f);
    }

    private static void Hint(string text) => EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);

    internal static T Kinds<T>(T now) where T : Enum
    {
        T[] all = (T[])Enum.GetValues(typeof(T));
        int chosen = GUILayout.SelectionGrid(Array.IndexOf(all, now), all.Select(kind => ObjectNames.NicifyVariableName(kind.ToString())).ToArray(), 3, EditorStyles.miniButton);
        return all[chosen];
    }

    private static void Items()
    {
        _filter = EditorGUILayout.TextField(_filter, EditorStyles.toolbarSearchField);
        List<CatalogEntry> shown = LevelTool.Catalog.Entries.Where(entry => _filter.Length == 0
            || entry.Name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0 || entry.Category.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(ItemsHeight));
        if (shown.Count == 0) Hint($"Nothing in the catalog matches \"{_filter}\".");
        foreach (IGrouping<string, CatalogEntry> category in shown.GroupBy(entry => entry.Category))
        {
            EditorGUILayout.LabelField(category.Key, EditorStyles.boldLabel);
            foreach (CatalogEntry entry in category)
                if (GUILayout.Toggle(entry.Id == LevelPlacing.ItemId, new GUIContent(entry.Name, Tooltip(entry)), EditorStyles.miniButton)) LevelPlacing.ItemId = entry.Id;
        }
        GUILayout.EndScrollView();
    }

    private static string Tooltip(CatalogEntry entry)
    {
        if (entry.Prefab == null) return "Its prefab is missing from the catalog.";
        if (_tooltips.TryGetValue(entry.Prefab, out string known)) return known;
        (ItemHeft heft, string weight) = LevelCatalog.Describe(entry.Prefab);
        string what = heft switch
        {
            ItemHeft.Fixed => "Fixed: stays where it is and stops everything.",
            ItemHeft.Loose => $"Loose ({weight}): can be shoved and grabbed.",
            _ => "Decor: no collider, so it stops nothing.",
        };
        Vector3 size = LevelCatalog.Footprint(entry.Prefab).size;
        return _tooltips[entry.Prefab] = $"{what}\n{size.x:0.##} x {size.z:0.##} m, {size.y:0.##} m high";
    }
}
