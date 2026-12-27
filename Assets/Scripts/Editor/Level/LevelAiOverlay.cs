using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

/// <summary>Switches for what the level editor shows of how a level plays, and what each one found or lacks.</summary>
[Overlay(typeof(SceneView), "ruby-level-ai", "Level AI", defaultDisplay = true)]
internal sealed class LevelAiOverlay : IMGUIOverlay, ITransientOverlay
{
    private static readonly GUIContent SightToggle = new("Sight", "Where an enemy at their post would notice Ruby.");
    private static readonly GUIContent HidingToggle = new("Hiding", "Where nobody at their post would notice Ruby, and where she stays hidden in a fight.");
    private static GUIStyle _note;

    public bool visible => LevelTool.IsActive && LevelTool.CanEdit(out _);

    public override void OnGUI()
    {
        _note ??= new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
        using var _ = new GUILayout.VerticalScope(GUILayout.Width(LevelOverlay.Width));

        if (Switch(AiView.Sight, SightToggle))
        {
            int walking = LevelAi.WalkingCount;
            Note($"{Count(LevelAi.EnemyCount, "enemy", "enemies")} at their posts" + (walking > 0 ? $". {walking} of them walk a route, shown from their post only." : "."));
            Key(LevelAiDrawing.Seen, "notices Ruby");
        }
        if (Switch(AiView.Hiding, HidingToggle))
        {
            Key(LevelAiDrawing.Pocket, "behind an object: hidden in a fight too");
            Key(LevelAiDrawing.Unseen, "only out of view for now");
        }
        if (LevelAi.Working) Note("Working it out…");
    }

    /// <summary>One overlay's switch. True when it is on and has something to say, having said itself what it lacks.</summary>
    private static bool Switch(AiView view, GUIContent label)
    {
        bool on = EditorGUILayout.ToggleLeft(label, (LevelAi.On & view) != 0, EditorStyles.boldLabel);
        LevelAi.On = on ? LevelAi.On | view : LevelAi.On & ~view;
        if (!on) return false;
        string missing = LevelAi.Missing(view);
        if (missing.Length > 0) EditorGUILayout.HelpBox(missing, MessageType.Warning);
        return missing.Length == 0;
    }

    private static void Note(string text) => EditorGUILayout.LabelField(text, _note);

    private static void Key(Color colour, string text)
    {
        using var _ = new GUILayout.HorizontalScope();
        Rect swatch = GUILayoutUtility.GetRect(12f, 12f, GUILayout.Width(12f));
        colour.a = 1f;
        EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 3f, 12f, 12f), colour);
        Note(text);
    }

    private static string Count(int number, string one, string many) => $"{number} {(number == 1 ? one : many)}";
}

/// <summary>Draws the overlays on the floor, under the plan's lines.</summary>
internal static class LevelAiDrawing
{
    internal static readonly Color Seen = new(0.3f, 0.55f, 1f, 0.4f);
    internal static readonly Color Pocket = new(0.2f, 1f, 0.35f, 0.5f);
    internal static readonly Color Unseen = new(0.7f, 0.95f, 0.7f, 0.18f);

    private static readonly GridOverlay _cells = new();
    private static LevelSightMap _shown;
    private static int _version;

    [InitializeOnLoadMethod]
    private static void Hook() => AssemblyReloadEvents.beforeAssemblyReload += Dispose;

    public static void Draw(SceneView view)
    {
        AiView on = LevelAi.On & (AiView.Sight | AiView.Hiding);
        LevelSightMap map = LevelAi.Sight;
        if (on == 0 || map == null || map.Grid == null) return;
        if (map != _shown)
        {
            _shown = map;
            _version++;
        }

        PathGrid grid = map.Grid;
        Vector2Int last = grid.CellOf(grid.CellCount - 1);
        long key = _version * 4L + (long)on;
        if (_cells.NeedsRebuild(key, last.x + 1, last.y + 1)) Fill(map, on);
        // It refills only so often, and nothing else would ask for the repaint that shows a switch flicked in between.
        if (!_cells.Shows(key)) view.Repaint();
        Vector3 half = new Vector3(grid.CellSize, 0f, grid.CellSize) * 0.5f;
        _cells.Draw(grid.CellToWorld(Vector2Int.zero) - half, new Vector2(last.x + 1, last.y + 1) * grid.CellSize);
    }

    private static void Fill(LevelSightMap map, AiView on)
    {
        Color32 clear = Color.clear;
        Color32 seen = (on & AiView.Sight) != 0 ? Seen : clear;
        Color32 pocket = (on & AiView.Hiding) != 0 ? Pocket : clear, unseen = (on & AiView.Hiding) != 0 ? Unseen : clear;
        Color32[] pixels = _cells.Pixels;
        _cells.ClearMarkers();
        for (int cell = 0; cell < pixels.Length; cell++)
            pixels[cell] = map[cell] switch { Cover.Seen => seen, Cover.Pocket => pocket, Cover.Unseen => unseen, _ => clear };
        _cells.Upload();
    }

    /// <summary>Frees what is drawn with. The next Draw makes it again.</summary>
    public static void Dispose()
    {
        _cells.Dispose();
        _shown = null;
    }
}
