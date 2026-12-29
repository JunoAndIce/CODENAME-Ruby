using UnityEditor;
using UnityEngine;

/// <summary>Says in the Inspector why an object the level editor made can't be edited there, and where to edit it instead.</summary>
[InitializeOnLoad]
public static class LevelHeaderNote
{
    // Looked up once a selection: finding the plan searches the project, and the header draws on every repaint.
    private static string _note;

    static LevelHeaderNote()
    {
        Selection.selectionChanged += () => _note = null;
        Editor.finishedDefaultHeaderGUI += Draw;
    }

    private static void Draw(Editor editor)
    {
        if (editor.target is not GameObject go) return;
        LevelRoot root = go.GetComponentInParent<LevelRoot>(true);
        // What somebody placed there by hand isn't locked, and isn't the plan's.
        if (root == null || root.gameObject == go || (go.hideFlags & HideFlags.NotEditable) == 0) return;
        if (_note == null)
        {
            LevelPlan plan = LevelRebuild.PlanForActiveScene(out string why);
            _note = plan != null ? $"Made by the level plan {plan.name}. Edit it with the Level tool: this object is rebuilt from the plan."
                : $"Made by a level plan. Edit it with the Level tool, once the scene has one plan again. {why}";
        }
        EditorGUILayout.HelpBox(_note, MessageType.Info);
    }
}
