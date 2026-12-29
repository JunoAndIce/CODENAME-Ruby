using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Plays the open level, from Ruby's start or from any point on its floor. The point is for that one play: her start marker
/// and the scene are never touched, so leaving Play puts her back.
/// </summary>
public static class LevelPlay
{
    private const string Title = "Level Editor";
    // Entering Play reloads the scripts, and this outlives that.
    private const string StartKey = "Ruby.LevelPlay.Start";
    private static readonly Vector3 None = Vector3.positiveInfinity;

    [InitializeOnLoadMethod]
    private static void Hook() => EditorApplication.playModeStateChanged += change =>
    {
        if (change == PlayModeStateChange.EnteredPlayMode && TakeStart(out Vector3 point)) StartRubyAt(point);
    };

    /// <summary>Plays from Ruby's start. False, saying why, when Play can't be entered now.</summary>
    public static bool Play(out string why)
    {
        SessionState.EraseVector3(StartKey);
        return Enter(out why);
    }

    /// <summary>Plays with Ruby starting at `point`, this once. False, saying why, when she can't stand there or Play can't be entered now.</summary>
    public static bool PlayFrom(Vector3 point, out string why)
    {
        why = WhyNotNow();
        if (why.Length > 0) return false;
        if (!LevelRebuild.ActiveLevel(out _, out _, out PathGrid grid) || grid == null)
        {
            why = "There is no built level with a PathGrid here to play.";
            return false;
        }
        // The last bake can be older than the last edit.
        grid.Bake();
        why = WhyNotFrom(grid, point);
        if (why.Length > 0) return false;
        KeepStart(point);
        return Enter(out why);
    }

    private static bool Enter(out string why)
    {
        why = WhyNotNow();
        if (why.Length > 0) return false;
        Scene scene = SceneManager.GetActiveScene();
        if (scene.isDirty) Debug.LogWarning($"{Title}: {scene.name} has unsaved changes. They are in this play, but if Ruby dies the restart loads the level as it was last saved.");
        EditorApplication.EnterPlaymode();
        return true;
    }

    private static string WhyNotNow() =>
        EditorApplication.isPlayingOrWillChangePlaymode ? "It is playing already."
        : EditorApplication.isCompiling || EditorApplication.isUpdating ? "Wait for the scripts to finish compiling."
        : EditorUtility.scriptCompilationFailed ? "The scripts have errors, and Unity won't play until they are fixed. The Console lists them."
        : "";

    /// <summary>Why Ruby can't start at `point`, or empty when she can. Only on a baked grid.</summary>
    internal static string WhyNotFrom(PathGrid grid, Vector3 point)
    {
        point.y = grid.transform.position.y;
        return !grid.Covers(point) ? "That is off the level. Point at the floor Ruby should start on."
            : !grid.IsOpenSpot(point) ? "Something solid stands there. Point at open floor for Ruby to start on."
            : "";
    }

    internal static void KeepStart(Vector3 point) => SessionState.SetVector3(StartKey, point);

    /// <summary>The kept point, forgotten as it is read, or the next play would start there too.</summary>
    internal static bool TakeStart(out Vector3 point)
    {
        point = SessionState.GetVector3(StartKey, None);
        SessionState.EraseVector3(StartKey);
        return !float.IsInfinity(point.x);
    }

    private static void StartRubyAt(Vector3 point)
    {
        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        if (player == null || !player.TryGetComponent(out Rigidbody body))
        {
            Debug.LogError($"{Title}: the scene has no Ruby with a Rigidbody, so the play couldn't start from {PoliceStationBuilder.Spot(new Vector2(point.x, point.z))}.");
            return;
        }
        MoveTo(body, point);
        Debug.Log($"{Title}: playing from {PoliceStationBuilder.Spot(new Vector2(point.x, point.z))}. If Ruby dies she restarts at the level's own start.");
    }

    /// <summary>Puts the body over `point` at the height it has, and its whole prefab with it.</summary>
    internal static void MoveTo(Rigidbody body, Vector3 point)
    {
        Vector3 from = body.transform.position;
        body.transform.root.position += new Vector3(point.x - from.x, 0f, point.z - from.z);
        // A deliberate teleport sets both, or the next physics step pushes the old place back into the Transform.
        body.position = body.transform.position;
    }
}
