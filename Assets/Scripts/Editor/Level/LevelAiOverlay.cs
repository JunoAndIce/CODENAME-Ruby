using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

/// <summary>Switches for what the level editor shows of how a level plays, and what each one found or lacks.</summary>
[Overlay(typeof(SceneView), "ruby-level-ai", "Level AI", defaultDisplay = true)]
internal sealed class LevelAiOverlay : IMGUIOverlay, ITransientOverlay
{
    private static readonly GUIContent SightToggle = new("Sight", "Where an enemy at their post would notice Ruby.");
    private static readonly GUIContent HidingToggle = new("Hiding", "Where nobody at their post would notice Ruby, and where she stays hidden in a fight.");
    private static readonly GUIContent SoundToggle = new("Sound", "How far a sound carries from the point asked about, and who hears it.");
    private static readonly GUIContent FightToggle = new("Fight", "Who a fight at the point asked about pulls in.");
    private static readonly GUIContent SpeedLabel = new("Speed", "How fast it hits, in m/s.");
    private static readonly GUIContent RoomsToggle = new("Rooms", "How many ways out each room has, and its longest view when that is past an enemy's View Range.");
    private const string NothingAsked = "Choose Ask (key 8) and click the floor or an enemy.";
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
            Key(LevelAiDrawing.Pocket, "just behind an object: hidden in a fight too");
            Key(LevelAiDrawing.Unseen, "out of view for now");
        }
        if (Switch(AiView.Sound, SoundToggle)) Sound();
        if (Switch(AiView.Fight, FightToggle)) Fight();
        if (Switch(AiView.Rooms, RoomsToggle)) Rooms();
        if (LevelAi.Working) Note("Working it out…");
    }

    private static void Sound()
    {
        LevelAi.SoundKind = LevelPalette.Kinds(LevelAi.SoundKind);
        if (LevelAi.SoundKind == LevelSound.Impact && LevelAi.Rules is StimulusRules rules)
        {
            // The usual label is so wide that the panel has no room left for the slider's track.
            EditorGUIUtility.labelWidth = 45f;
            EditorGUI.BeginChangeCheck();
            float speed = EditorGUILayout.Slider(SpeedLabel, LevelAi.ImpactSpeedFor(rules), rules.NoticeSpeed, rules.AlarmSpeed);
            if (EditorGUI.EndChangeCheck()) LevelAi.SetImpactSpeed(speed);
            EditorGUIUtility.labelWidth = 0f;
        }
        if (LevelAi.Point == null) Note(NothingAsked);
        if (LevelAi.Heard is not Earshot heard) return;
        Note(heard.Status != FloorReach.Status.Reached ? NoFloor(heard.Status)
            : $"{heard.Loudness:0.#} m: {(heard.Hearers.Count == 0 ? "nobody hears it" : Count(heard.Hearers.Count, "hears it", "hear it"))}.");
        Astray(heard.OffFloor.Count);
        if (LevelAi.RoomMaps > 0) Note($"{Count(LevelAi.RoomMaps, "room has a map of its own", "rooms have a map of their own")}, which may ignore this sound.");
    }

    private static void Fight()
    {
        if (LevelAi.Point == null) Note(NothingAsked);
        if (LevelAi.Fight is not FightSpread fight) return;
        Note(Said(fight));
        Astray(fight.OffFloor.Count);
        if (fight.AtOnce.Count + fight.Later.Count > 0) Note("They join by being told, or by seeing a mate fire. Solid lines join at once, dotted ones only if whoever they join has seen Ruby.");
    }

    /// <summary>A fight in one sentence or two.</summary>
    internal static string Said(FightSpread fight)
    {
        if (fight.Status != FloorReach.Status.Reached) return NoFloor(fight.Status);
        if (fight.Total == 0) return "Nobody at their post would notice Ruby here, so no fight starts.";
        string who = fight.ByEnemy ? "A fight they start pulls in" : "A fight here pulls in";
        string joined = fight.Total == 1 ? fight.ByEnemy ? " nobody else." : " only the one who sees her."
            : $" {fight.Total}: {fight.Starters.Count + fight.AtOnce.Count} at once{(fight.Later.Count > 0 ? $", {fight.Later.Count} as it spreads" : "")}.";
        return who + joined + (fight.HearShots.Count > 0 ? $" {fight.HearShots.Count} more {(fight.HearShots.Count == 1 ? "hears" : "hear")} the shooting." : "");
    }

    private static void Rooms()
    {
        int deadEnds = 0;
        foreach (LevelRoomView view in LevelAi.Rooms) if (view.IsDeadEnd) deadEnds++;
        Note($"{Count(LevelAi.Rooms.Count, "room", "rooms")}, {Count(deadEnds, "dead end", "dead ends")}.");
        Key(LevelAiDrawing.DeadEnd, "one way out, or none");
        Note(LevelAi.HasRuby ? "A line crosses a room where Ruby can be further off than an enemy sees." : "This scene has no Ruby, so long views can't be measured.");
    }

    /// <summary>What stands under a room's name.</summary>
    internal static string Said(LevelRoomView view) =>
        (view.WaysOut.Count == 0 ? "No way out" : Count(view.WaysOut.Count, "way out", "ways out")) + (view.LongView is { } line ? $"\nview {line.Metres:0} m" : "");

    private static string NoFloor(FloorReach.Status status) => status == FloorReach.Status.NoGrid
        ? "That point is on no floor, so nothing can be worked out there."
        : "There is no floor to stand on at that point (inside a wall?), so nothing can be worked out there.";

    private static void Astray(int count)
    {
        if (count > 0) EditorGUILayout.HelpBox($"{Count(count, "enemy stands", "enemies stand")} on no floor, so they hear nobody and nobody hears them.", MessageType.Warning);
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

    internal static readonly Color DeadEnd = new(1f, 0.5f, 0.1f);
    private static readonly Color RoomWhite = new(1f, 1f, 1f, 0.85f);

    private static readonly Color SoundAmber = new(1f, 0.7f, 0.1f);
    private static readonly Color FightViolet = new(0.85f, 0.45f, 1f);
    // How solid a sound's floor is at its source and where it dies away.
    private const float Loudest = 0.55f, Faintest = 0.12f;
    private const float RingLine = 4f, DimLine = 2f, HearerRing = 0.7f, FighterRing = 0.85f, WayOutMark = 0.35f;

    private static readonly GridOverlay _cells = new(), _soundCells = new();
    private static LevelSightMap _shown;
    private static GUIStyle _roomNote;
    private static Earshot _heard;
    private static int _version, _soundVersion;

    [InitializeOnLoadMethod]
    private static void Hook() => AssemblyReloadEvents.beforeAssemblyReload += Dispose;

    public static void Draw()
    {
        DrawMap();
        if ((LevelAi.On & AiView.Rooms) != 0) foreach (LevelRoomView room in LevelAi.Rooms) DrawRoom(room);
        if ((LevelAi.On & AiView.Sound) != 0 && LevelAi.Heard is Earshot heard) DrawSound(heard);
        if ((LevelAi.On & AiView.Fight) != 0 && LevelAi.Fight is FightSpread fight) DrawFight(fight);
        if ((LevelAi.On & (AiView.Sound | AiView.Fight)) == 0 || LevelAi.Point is not Vector2 at) return;
        Handles.color = Color.white;
        Handles.DrawWireDisc(LevelDrawing.OnFloor(at), Vector3.up, 0.3f, DimLine);
        Handles.DrawSolidDisc(LevelDrawing.OnFloor(at), Vector3.up, 0.1f);
    }

    private static void DrawRoom(LevelRoomView view)
    {
        // A rebuild has replaced it, and a new answer is on its way.
        if (view.Room == null) return;
        Color colour = view.IsDeadEnd ? DeadEnd : RoomWhite;
        Handles.color = colour;
        foreach (Vector3 way in view.WaysOut) Handles.DrawSolidDisc(OnFloor(way), Vector3.up, WayOutMark);
        if (view.LongView is { } line)
        {
            Handles.DrawDottedLine(OnFloor(line.From), OnFloor(line.To), 3f);
            Handles.DrawWireDisc(OnFloor(line.From), Vector3.up, WayOutMark, DimLine);
            Handles.DrawWireDisc(OnFloor(line.To), Vector3.up, WayOutMark, DimLine);
        }
        // Under the room's name, which stands at the same point.
        _roomNote ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.UpperCenter, contentOffset = new Vector2(0f, 9f) };
        _roomNote.normal.textColor = colour;
        Handles.Label(OnFloor(view.Room.AreaOf(0).Centre), LevelAiOverlay.Said(view), _roomNote);
    }

    private static void DrawSound(Earshot heard)
    {
        if (heard.Grid == null) return;
        if (heard != _heard)
        {
            _heard = heard;
            _soundVersion++;
        }
        if (Refill(_soundCells, new CellLayout(heard.Grid), _soundVersion))
        {
            Color32[] pixels = _soundCells.Pixels;
            System.Array.Clear(pixels, 0, pixels.Length);
            _soundCells.ClearMarkers();
            for (int i = 0; i < heard.Ground.Count; i++)
            {
                if (!heard.Grid.WorldToCell(heard.Ground[i], out Vector2Int cell)) continue;
                Color colour = SoundAmber;
                colour.a = Mathf.Lerp(Loudest, Faintest, heard.Metres[i] / heard.Loudness);
                pixels[heard.Grid.Index(cell)] = colour;
            }
            _soundCells.Upload();
        }
        Lay(_soundCells, new CellLayout(heard.Grid));
        foreach (EnemyController hearer in heard.Hearers) Ring(hearer, SoundAmber, HearerRing, RingLine);
    }

    private static void DrawFight(FightSpread fight)
    {
        foreach (EnemyController starter in fight.Starters)
        {
            Ring(starter, FightViolet, FighterRing, RingLine);
            // Who it began with, told from who joined.
            Ring(starter, FightViolet, FighterRing + 0.25f, RingLine);
        }
        foreach ((EnemyController from, EnemyController to) in fight.AtOnce) Link(from, to, true);
        foreach ((EnemyController from, EnemyController to) in fight.Later) Link(from, to, false);
        Color dim = FightViolet;
        dim.a = 0.45f;
        foreach (EnemyController hearer in fight.HearShots) Ring(hearer, dim, FighterRing, DimLine);
    }

    private static void Link(EnemyController from, EnemyController to, bool atOnce)
    {
        // A rebuild has replaced them, and a new answer is on its way.
        if (from == null || to == null) return;
        Handles.color = FightViolet;
        Vector3 a = OnFloor(from), b = OnFloor(to);
        if (atOnce) Handles.DrawAAPolyLine(RingLine, a, b);
        else Handles.DrawDottedLine(a, b, 5f);
        Ring(to, FightViolet, FighterRing, atOnce ? RingLine : DimLine);
    }

    private static void Ring(EnemyController enemy, Color colour, float radius, float width)
    {
        if (enemy == null) return;
        Handles.color = colour;
        Handles.DrawWireDisc(OnFloor(enemy), Vector3.up, radius, width);
    }

    private static Vector3 OnFloor(EnemyController enemy) => OnFloor(enemy.transform.position);
    private static Vector3 OnFloor(Vector3 at) => LevelDrawing.OnFloor(new Vector2(at.x, at.z));

    private static void DrawMap()
    {
        AiView on = LevelAi.On & (AiView.Sight | AiView.Hiding);
        LevelSightMap map = LevelAi.Sight;
        // The panel says why in place of the greens' key. Sight, on the same map, doesn't need what Hiding lacks.
        if (LevelAi.Missing(AiView.Hiding).Length > 0) on &= ~AiView.Hiding;
        if (on == 0 || map == null || map.Grid == null) return;
        Paint(map, on);
        Lay(_cells, map.Layout);
    }

    /// <summary>A colour for each of the map's cells, painted again only when the map or what is on has changed.</summary>
    internal static Color32[] Paint(LevelSightMap map, AiView on)
    {
        if (map != _shown)
        {
            _shown = map;
            _version++;
        }
        if (Refill(_cells, map.Layout, _version * 4L + (long)on)) Fill(map, on);
        return _cells.Pixels;
    }

    private static bool Refill(GridOverlay cells, CellLayout layout, long key)
    {
        bool refill = cells.NeedsRebuild(key, layout.Width, layout.Depth);
        // It refills only so often, and nothing else would ask for the repaint that shows a switch flicked in between.
        if (!cells.Shows(key)) SceneView.RepaintAll();
        return refill;
    }

    private static void Lay(GridOverlay cells, CellLayout layout) =>
        cells.Draw(layout.Corner, new Vector2(layout.Width, layout.Depth) * layout.CellSize);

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
        _soundCells.Dispose();
        _shown = null;
        _heard = null;
    }
}
