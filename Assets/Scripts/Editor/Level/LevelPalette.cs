using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>What the drawing modes can place, for the Level panel: the kinds of wall, opening, enemy and marker, and the catalog.</summary>
internal static class LevelPalette
{
    private const float ItemsHeight = 190f;
    private static readonly GUIContent ScatterBox = new("Scatter", "Strews the picked thing about under a drag. Only for things nobody can bump into.");
    private static readonly GUIContent DensityLabel = new("Density", "How many for each square metre.");
    private static readonly GUIContent WidthLabel = new("Width", "How wide a strip the brush covers, in metres.");

    private static string _filter = "";
    private static Vector2 _scroll, _pieceScroll;
    private static GUIStyle _pieceStyle;
    // Reading a prefab's parts for every entry on every repaint is slow.
    private static readonly Dictionary<GameObject, string> _tooltips = new();

    // Finding them searches the project.
    private static List<IGrouping<string, LevelPiece>> _pieces;

    [InitializeOnLoadMethod]
    private static void ForgetWhenAssetsChange() => EditorApplication.projectChanged += Forget;

    internal static void Forget()
    {
        _tooltips.Clear();
        _pieces = null;
    }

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
                LevelPlacing.Scatters = EditorGUILayout.ToggleLeft(ScatterBox, LevelPlacing.Scatters);
                if (!LevelPlacing.Scatters)
                {
                    Hint("Click to place. R turns it, F mirrors it.");
                    break;
                }
                LevelScatter.Density = EditorGUILayout.Slider(DensityLabel, LevelScatter.Density, LevelScatter.LeastDensity, LevelScatter.MostDensity);
                LevelScatter.Width = EditorGUILayout.Slider(WidthLabel, LevelScatter.Width, LevelScatter.LeastWidth, LevelScatter.MostWidth);
                Hint("Drag to scatter it about. Shift-drag takes it up again, and nothing else.");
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
            case LevelMode.Stamp:
                Pieces();
                Hint("Click to stamp it. R turns it, F mirrors it. Damage lies along the wall nearest the cursor, and there R swaps its sides.");
                break;
            case LevelMode.State:
                Hint("Click a room, and Shift+click for more, then pick what state it is in. What that puts in it can be moved and deleted, and what you move is yours from then on.");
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

    private const float PieceRow = 52f, PiecesHeight = 320f, ThumbnailSize = 48f;

    private static void Pieces()
    {
        _pieces ??= LevelPieces.All().GroupBy(piece => piece.Category)
            .OrderBy(group => Array.IndexOf(LevelPieces.Headings, group.Key) is int at && at >= 0 ? at : LevelPieces.Headings.Length).ToList();
        if (_pieces.Count == 0)
        {
            Hint("There are no pieces yet. Select part of the level and press Save as piece.");
            return;
        }
        _pieceScroll = GUILayout.BeginScrollView(_pieceScroll, GUILayout.Height(PiecesHeight));
        foreach (IGrouping<string, LevelPiece> heading in _pieces)
        {
            EditorGUILayout.LabelField(heading.Key, EditorStyles.boldLabel);
            foreach (LevelPiece piece in heading)
                if (piece != null) PieceButton(piece);
        }
        GUILayout.EndScrollView();
    }

    private static void PieceButton(LevelPiece piece)
    {
        _pieceStyle ??= new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleLeft, fixedHeight = 0f, wordWrap = true, padding = new RectOffset((int)PieceRow + 4, 4, 2, 2) };
        Rect row = GUILayoutUtility.GetRect(GUIContent.none, _pieceStyle, GUILayout.Height(PieceRow), GUILayout.ExpandWidth(true));
        Event e = Event.current;
        if (e.type == EventType.ContextClick && row.Contains(e.mousePosition))
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Show in Project"), false, () => EditorGUIUtility.PingObject(piece));
            menu.ShowAsContext();
            e.Use();
        }
        bool chosen = LevelStamping.Piece == piece;
        Vector2 size = (Vector2)piece.Content.Size * LevelPlan.Tick;
        if (GUI.Toggle(row, chosen, $"{piece.name}\n{size.x:0.##} x {size.y:0.##} m", _pieceStyle) && !chosen) LevelStamping.Piece = piece;
        if (e.type == EventType.Repaint)
            LevelDrawing.Thumbnail(new Rect(row.x + 4f, row.y + (PieceRow - ThumbnailSize) * 0.5f, ThumbnailSize, ThumbnailSize), piece.Content, LevelTool.Catalog);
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
