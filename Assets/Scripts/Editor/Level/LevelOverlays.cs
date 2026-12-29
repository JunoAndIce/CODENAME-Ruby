using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

/// <summary>The level tool's panel: its modes, and the fields of whatever is selected. There only while the tool is on.</summary>
[Overlay(typeof(SceneView), "ruby-level", "Level", defaultDisplay = true)]
internal sealed class LevelOverlay : IMGUIOverlay, ITransientOverlay
{
    internal const float Width = 250f;
    private static readonly string[] ModeNames = Enum.GetNames(typeof(LevelMode));
    private static readonly GUIContent[] ModeButtons = ModeNames.Select((name, i) => new GUIContent($"{(i + 1) % 10} {name}", $"Key {(i + 1) % 10}")).ToArray();

    private static readonly GUIContent PlayButton = new("Play", "From Ruby's start. Key P plays from under the cursor instead.");

    private static readonly GUIContent DeleteButton = new("Delete", "Removes what is selected. Undo brings it back.");

    private static readonly GUIContent PieceButton = new("Save as piece", "Keeps what is selected under this name, to stamp into any level.");
    private static string _pieceName = "";

    public bool visible => LevelTool.IsActive;

    public override void OnGUI()
    {
        using var _ = new GUILayout.VerticalScope(GUILayout.Width(Width));
        float labels = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 80f;
        Contents();
        EditorGUIUtility.labelWidth = labels;
    }

    private static void Contents()
    {
        if (!LevelTool.CanEdit(out string why))
        {
            EditorGUILayout.HelpBox(why, MessageType.Info);
            if (LevelTool.IsUnbuilt && GUILayout.Button("Build it")) LevelTool.BuildFirst();
            return;
        }

        LevelTool.Mode = (LevelMode)GUILayout.SelectionGrid((int)LevelTool.Mode, ModeButtons, 3, EditorStyles.miniButton);
        if (GUILayout.Button(PlayButton) && !LevelPlay.Play(out why)) LevelTool.Edited(why);
        EditorGUILayout.Space(4f);
        LevelPalette.Draw(LevelTool.Mode);
        LevelPlan plan = LevelTool.Plan;
        switch (LevelTool.Selection.Count)
        {
            case 0: EditorGUILayout.LabelField("Nothing selected", EditorStyles.miniLabel); break;
            case 1: Fields(plan, LevelTool.Selection[0]); break;
            default:
                EditorGUILayout.LabelField(string.Join(", ", LevelTool.Selection.GroupBy(e => e.Kind).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}{(g.Count() > 1 ? "s" : "")}")), EditorStyles.boldLabel);
                break;
        }
        if (LevelTool.Selection.Count == 0) return;
        LevelStatePanel.Draw(plan);
        if (GUILayout.Button(DeleteButton)) LevelTool.Delete();
        using var row = new GUILayout.HorizontalScope();
        _pieceName = EditorGUILayout.TextField(_pieceName);
        // Once the panel is drawn: it can ask a question, and a dialog in the middle of drawing breaks the panel's layout.
        if (GUILayout.Button(PieceButton, GUILayout.Width(100f))) EditorApplication.delayCall += () => LevelTool.SaveAsPiece(_pieceName);
    }

    // ---------------------------------------------------------------- one element's fields

    private static void Fields(LevelPlan plan, LevelRef element)
    {
        switch (element.Kind)
        {
            case LevelElement.Room when plan.Rooms.Find(e => e.Id == element.Id) is LevelRoom room: RoomFields(plan, room); break;
            case LevelElement.Wall when plan.Walls.Find(e => e.Id == element.Id) is LevelWall wall:
                EditorGUILayout.LabelField("Wall", $"{LevelGeometry.ToMetres(wall.To - wall.From):0.##} m");
                break;
            case LevelElement.Opening when plan.Openings.Find(e => e.Id == element.Id) is LevelOpening opening: OpeningFields(plan, opening); break;
            case LevelElement.Item when plan.Items.Find(e => e.Id == element.Id) is LevelItem item: ItemFields(plan, item); break;
            case LevelElement.Enemy when plan.Enemies.Find(e => e.Id == element.Id) is LevelEnemy enemy: EnemyFields(plan, enemy); break;
            case LevelElement.Marker when plan.Markers.Find(e => e.Id == element.Id) is LevelMarker marker: MarkerFields(plan, marker); break;
        }
    }

    private static void RoomFields(LevelPlan plan, LevelRoom room)
    {
        Field(plan, "Rename room", LevelGroups.Shell, room.Name, value => EditorGUILayout.DelayedTextField("Room", value), value => room.Name = value);
        Field(plan, "Room outside", LevelGroups.Shell, room.Outside, value => EditorGUILayout.Toggle(new GUIContent("Outside", "Open to the sky: pavement, and the walls it shares are the building's outer ones."), value), value => room.Outside = value);
        float area = room.Rects.Sum(rect => (float)rect.width * rect.height) * LevelPlan.Tick * LevelPlan.Tick;
        // Rectangles of one room may lie over each other, which would count that floor twice.
        if (room.Rects.Count == 1) EditorGUILayout.LabelField("Size", $"{LevelGeometry.ToMetres(room.Rects[0].width):0.##} x {LevelGeometry.ToMetres(room.Rects[0].height):0.##} m ({area:0.#} m²)");
        else EditorGUILayout.LabelField("Size", $"{room.Rects.Count} rectangles");
    }

    private static void OpeningFields(LevelPlan plan, LevelOpening opening)
    {
        Field(plan, "Change opening", LevelGroups.Shell, opening.Kind, value => (OpeningKind)EditorGUILayout.EnumPopup("Opening", value), value => opening.Kind = value);
        EditorGUILayout.LabelField("Width", $"{LevelGeometry.ToMetres(opening.To - opening.From):0.##} m");
    }

    private static void ItemFields(LevelPlan plan, LevelItem item)
    {
        List<CatalogEntry> entries = LevelTool.Catalog.Entries;
        int index = entries.FindIndex(entry => entry.Id == item.CatalogId);
        if (index < 0) EditorGUILayout.HelpBox($"The catalog has no \"{item.CatalogId}\". Pick what it should be.", MessageType.Error);
        if (item.FromState) EditorGUILayout.LabelField("From the room's state", "a reroll replaces it; change it and it is yours", EditorStyles.miniLabel);
        Edit change = (label, set) => LevelEdits.EditItem(plan, label, item, set, LevelTool.Catalog);
        Field(change, "Change item", index, value => EditorGUILayout.Popup("Item", value, entries.Select(entry => $"{entry.Category}/{entry.Name}").ToArray()),
            value => item.CatalogId = entries[value].Id);
        At(change, item.Position, value => item.Position = value);
        Facing(change, item.Yaw, value => item.Yaw = value);
        Field(change, "Mirror item", item.Mirror, value => EditorGUILayout.Toggle("Mirrored", value), value => item.Mirror = value);
        if (item.On >= 0 && plan.Items.Find(other => other.Id == item.On) is LevelItem under)
            EditorGUILayout.LabelField("Stands on", LevelTool.Catalog.Find(under.CatalogId)?.Name ?? under.CatalogId);
        EditorGUI.BeginChangeCheck();
        float scale = EditorGUILayout.DelayedFloatField("Scale", item.Scale.x);
        if (!EditorGUI.EndChangeCheck()) return;
        if (scale <= 0f) LevelTool.Edited("An item's scale must be above 0.");
        else
        {
            // Along with the other axes, so an import that stretched one keeps its shape.
            float ratio = scale / item.Scale.x;
            Set(change, "Scale item", () => item.Scale *= ratio);
        }
    }

    private static void EnemyFields(LevelPlan plan, LevelEnemy enemy)
    {
        Field(plan, "Change enemy", LevelGroups.Enemies, enemy.Kind, value => (EnemyKind)EditorGUILayout.EnumPopup("Enemy", value), value => enemy.Kind = value);
        EditorGUILayout.LabelField("Gun", enemy.Gun);
        At(plan, LevelGroups.Enemies, enemy.Position, value => enemy.Position = value);
        Facing(plan, LevelGroups.Enemies, enemy.Yaw, value => enemy.Yaw = value);
        using var _ = new GUILayout.HorizontalScope();
        EditorGUILayout.LabelField("Route", enemy.Route.Count == 0 ? "stands at their post" : $"{enemy.Route.Count} points");
        if (enemy.Route.Count > 0 && GUILayout.Button("Clear", GUILayout.Width(50f))) Set(plan, "Clear route", LevelGroups.Enemies, enemy.Route.Clear);
    }

    private static void MarkerFields(LevelPlan plan, LevelMarker marker)
    {
        EditorGUILayout.LabelField("Marker", ObjectNames.NicifyVariableName(marker.Kind.ToString()));
        At(plan, LevelGroups.Markers, marker.Position, value => marker.Position = value);
        Facing(plan, LevelGroups.Markers, marker.Yaw, value => marker.Yaw = value);
    }

    /// <summary>How an element's own fields are changed: as one Undo step under a label.</summary>
    private delegate void Edit(string label, Action set);

    private static Edit Plain(LevelPlan plan, LevelGroups groups) => (label, set) => LevelEdits.Change(plan, label, groups, set);

    private static void At(LevelPlan plan, LevelGroups group, Vector2 at, Action<Vector2> set) => At(Plain(plan, group), at, set);

    private static void At(Edit change, Vector2 at, Action<Vector2> set)
    {
        using var _ = new GUILayout.HorizontalScope();
        EditorGUILayout.PrefixLabel("At");
        // Delayed, or each digit typed would be an edit and an undo step of its own.
        Field(change, "Move", at.x, value => EditorGUILayout.DelayedFloatField(value), value => set(new Vector2(value, at.y)));
        Field(change, "Move", at.y, value => EditorGUILayout.DelayedFloatField(value), value => set(new Vector2(at.x, value)));
    }

    private static void Facing(LevelPlan plan, LevelGroups group, float yaw, Action<float> set) => Facing(Plain(plan, group), yaw, set);

    private static void Facing(Edit change, float yaw, Action<float> set) =>
        Field(change, "Turn", yaw, value => EditorGUILayout.DelayedFloatField(new GUIContent("Facing", "Degrees clockwise from up the screen."), value), set);

    private static void Field<T>(LevelPlan plan, string label, LevelGroups groups, T now, Func<T, T> draw, Action<T> set) =>
        Field(Plain(plan, groups), label, now, draw, set);

    private static void Field<T>(Edit change, string label, T now, Func<T, T> draw, Action<T> set)
    {
        EditorGUI.BeginChangeCheck();
        T value = draw(now);
        if (EditorGUI.EndChangeCheck()) Set(change, label, () => set(value));
    }

    private static void Set(LevelPlan plan, string label, LevelGroups groups, Action set) => Set(Plain(plan, groups), label, set);

    private static void Set(Edit change, string label, Action set)
    {
        change(label, set);
        LevelTool.Edited(null);
    }
}

/// <summary>What is wrong with the open level, worst first. A click goes there.</summary>
[Overlay(typeof(SceneView), "ruby-level-problems", "Level Problems", defaultDisplay = true)]
internal sealed class LevelProblemsOverlay : IMGUIOverlay, ITransientOverlay
{
    private const float Row = 34f, MostRows = 7f;
    private Vector2 _scroll;
    private GUIStyle _row;

    public bool visible => LevelTool.IsActive && LevelTool.CanEdit(out _);

    public override void OnGUI()
    {
        using var _ = new GUILayout.VerticalScope(GUILayout.Width(LevelOverlay.Width + 60f));
        EditorGUILayout.LabelField(LevelProblems.Heading(LevelTool.Plan), EditorStyles.boldLabel);
        if (!LevelProblems.HasChecked(LevelTool.Plan))
        {
            EditorGUILayout.LabelField("The list fills in a moment after a build. If it doesn't, turn the tool off and on.", EditorStyles.wordWrappedMiniLabel);
            return;
        }
        IReadOnlyList<LevelProblem> problems = LevelProblems.Current;
        if (problems.Count == 0) return;

        _row ??= new GUIStyle(EditorStyles.label) { wordWrap = true, fontSize = 11, alignment = TextAnchor.MiddleLeft };
        _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(Mathf.Min(problems.Count, MostRows) * Row));
        foreach (LevelProblem problem in problems)
            if (GUILayout.Button(new GUIContent(problem.Message, Icon(problem.Severity)), _row, GUILayout.Height(Row - 2f)))
                LevelTool.Show(problem);
        GUILayout.EndScrollView();
    }

    private static Texture Icon(Severity severity) => EditorGUIUtility.IconContent(severity switch
    {
        Severity.Error => "console.erroricon.sml",
        Severity.Warning => "console.warnicon.sml",
        _ => "console.infoicon.sml",
    }).image;
}
