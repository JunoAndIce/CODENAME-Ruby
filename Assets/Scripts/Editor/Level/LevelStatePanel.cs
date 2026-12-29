using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The part of the Level panel that gives the selected rooms a kind and a state.</summary>
internal static class LevelStatePanel
{
    private static readonly (RoomState state, GUIContent button)[] States =
    {
        (RoomState.Intact, new GUIContent("Intact", "Takes away what a state broke here. What the Wolves brought stays.")),
        (RoomState.Worn, new GUIContent("Worn", "Let go: leaks, cracks and litter, and nothing in the way.")),
        (RoomState.Wrecked, new GUIContent("Wrecked", "Heaps of rubble to walk round. Every doorway can still be reached.")),
        (RoomState.RubbleFilled, new GUIContent("Rubble-filled", "Rubble from wall to wall, with winding ways through it.")),
    };
    private static readonly GUIContent WolvesBox = new("In use by the Wolves", "Lays out what they brought, whatever state the room is in.");
    private static readonly GUIContent RerollButton = new("Reroll", "Lays it out another way. What you placed or moved yourself stays.");
    private static readonly GUIContent KindLabel = new("Kind", "What the room is for, which decides what lies about in it. It shows the next time a state is picked or rerolled.");

    /// <summary>A room's kind and state in a few words, for the floor plan.</summary>
    public static string Describe(LevelRoom room) =>
        $"{room.Kind}, {States.First(each => each.state == room.State).button.text.ToLowerInvariant()}{(room.Wolves ? ", the Wolves'" : "")}";

    public static void Draw(LevelPlan plan)
    {
        List<LevelRoom> rooms = plan.Rooms.FindAll(room => LevelTool.Selection.Contains(new LevelRef(LevelElement.Room, room.Id)));
        if (rooms.Count == 0) return;
        LevelDressing dressing = LevelRebuild.Dressing(out string why);
        if (dressing == null)
        {
            EditorGUILayout.HelpBox(why, MessageType.Warning);
            return;
        }

        Kind(plan, rooms, dressing);
        using (new GUILayout.HorizontalScope())
            foreach ((RoomState state, GUIContent button) in States)
            {
                bool all = rooms.TrueForAll(room => room.State == state);
                // Pressing the one they are all in lays it out again, but there is nothing to lay out in an intact room.
                if (GUILayout.Toggle(all, button, EditorStyles.miniButton) != all && !(all && state == RoomState.Intact))
                    Dress(rooms, () => LevelEdits.SetState(plan, rooms, state, LevelTool.Catalog, dressing));
            }

        using var row = new GUILayout.HorizontalScope();
        bool used = rooms.TrueForAll(room => room.Wolves);
        EditorGUI.showMixedValue = !used && rooms.Exists(room => room.Wolves);
        if (EditorGUILayout.ToggleLeft(WolvesBox, used) != used) Dress(rooms, () => LevelEdits.SetWolves(plan, rooms, !used, LevelTool.Catalog, dressing));
        EditorGUI.showMixedValue = false;
        using var _ = new EditorGUI.DisabledScope(!rooms.Exists(room => LevelDresser.IsDressed(room, false) || LevelDresser.IsDressed(room, true)));
        if (GUILayout.Button(RerollButton, GUILayout.Width(60f))) Dress(rooms, () => LevelEdits.Reroll(plan, rooms, LevelTool.Catalog, dressing));
    }

    // Says at once what is wrong with the dressing. What only found no room is in the problems list, as it is no fault.
    private static void Dress(List<LevelRoom> rooms, Action change)
    {
        change();
        LevelTool.Edited(string.Join("\n", rooms.SelectMany(room => room.Damage.Faults.Concat(room.WolvesThings.Faults).Select(fault => $"{room.Name}: {fault}"))));
    }

    private static void Kind(LevelPlan plan, List<LevelRoom> rooms, LevelDressing dressing)
    {
        // One the dressing doesn't know is still what the room says, so it is shown.
        string[] kinds = dressing.Kinds.Select(kind => kind.Name).Union(rooms.Select(room => room.Kind)).ToArray();
        EditorGUI.showMixedValue = rooms.Exists(room => room.Kind != rooms[0].Kind);
        EditorGUI.BeginChangeCheck();
        int chosen = EditorGUILayout.Popup(KindLabel, Array.IndexOf(kinds, rooms[0].Kind), kinds);
        EditorGUI.showMixedValue = false;
        if (!EditorGUI.EndChangeCheck()) return;
        LevelEdits.SetKind(plan, rooms, kinds[chosen]);
        LevelTool.Edited(null);
    }
}
