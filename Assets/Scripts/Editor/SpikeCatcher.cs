using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

/// <summary>
/// Catches a lag spike in Play mode as it happens: the Profiler records while you play, and a game frame that takes
/// longer than the threshold saves the Profiler's history (the frames before it too) to ProfilerCaptures/ and logs a
/// warning naming where that frame's time went, down to the script methods. A spike that comes only now and then
/// slipped past every recording started by hand; this one waits for it. Tools > Ruby > Spike Catcher turns it on,
/// and it stays on across sessions until turned off, since profiling every play session costs a little.
/// Open the saved .data in Window > Analysis > Profiler (Load) and go to the frame the warning names.
/// </summary>
[InitializeOnLoad]
public static class SpikeCatcher
{
    private const string EnabledKey = "Ruby.SpikeCatcher.Enabled";
    private const string ThresholdKey = "Ruby.SpikeCatcher.ThresholdMs";
    private const string MenuRoot = "Tools/Ruby/Spike Catcher";
    // Entering Play compiles shaders, JITs scripts and loads the scene: those first frames are always slow, and a
    // catcher that reported them would bury the spike it is for.
    private const float WarmUpSeconds = 2f;
    // One spike can run over a few frames; one capture covers it, and a run of spikes doesn't save a file a frame.
    private const float CooldownSeconds = 1f;
    private const int MaxCapturesPerSession = 10;
    // How far into a frame's hierarchy the warning goes, and what it leaves out as too small to matter.
    private const int MaxDepth = 14;
    private const int MaxLines = 45;
    private const float MinItemMs = 1f;

    private static int _lastFrameCount = -1;
    private static float _playStartedAt;
    private static float _lastCaptureAt = float.NegativeInfinity;
    private static int _captures;
    private static int _pendingProfilerFrame = -1;   // the Profiler's newest frame when a spike was seen: analysed once it has settled
    private static float _pendingDeltaMs;
    private static bool _saidStopped;

    static SpikeCatcher()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.update += Watch;
    }

    private static bool Enabled => EditorPrefs.GetBool(EnabledKey, false);
    private static float ThresholdMs => EditorPrefs.GetFloat(ThresholdKey, 50f);

    [MenuItem(MenuRoot + "/Enabled")]
    private static void Toggle()
    {
        EditorPrefs.SetBool(EnabledKey, !Enabled);
        Debug.Log(Enabled
            ? $"Spike Catcher on: in Play mode the Profiler records, and a frame over {ThresholdMs:0} ms is saved and explained. It starts with the next Play."
            : "Spike Catcher off.");
    }

    [MenuItem(MenuRoot + "/Enabled", true)]
    private static bool ToggleCheck()
    {
        Menu.SetChecked(MenuRoot + "/Enabled", Enabled);
        return true;
    }

    [MenuItem(MenuRoot + "/Threshold 33 ms")] private static void Threshold33() => SetThreshold(33f);
    [MenuItem(MenuRoot + "/Threshold 50 ms")] private static void Threshold50() => SetThreshold(50f);
    [MenuItem(MenuRoot + "/Threshold 100 ms")] private static void Threshold100() => SetThreshold(100f);
    [MenuItem(MenuRoot + "/Threshold 33 ms", true)] private static bool Threshold33Check() => CheckThreshold(33f);
    [MenuItem(MenuRoot + "/Threshold 50 ms", true)] private static bool Threshold50Check() => CheckThreshold(50f);
    [MenuItem(MenuRoot + "/Threshold 100 ms", true)] private static bool Threshold100Check() => CheckThreshold(100f);

    private static void SetThreshold(float ms)
    {
        EditorPrefs.SetFloat(ThresholdKey, ms);
        Debug.Log($"Spike Catcher threshold: {ms:0} ms.");
    }

    private static bool CheckThreshold(float ms)
    {
        Menu.SetChecked($"{MenuRoot}/Threshold {ms:0} ms", Mathf.Approximately(ThresholdMs, ms));
        return true;
    }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredPlayMode || !Enabled) return;
        _lastFrameCount = -1;
        _playStartedAt = Time.realtimeSinceStartup;
        _lastCaptureAt = float.NegativeInfinity;
        _captures = 0;
        _pendingProfilerFrame = -1;
        _saidStopped = false;
        ProfilerDriver.enabled = true;
        Debug.Log($"Spike Catcher is watching: a game frame over {ThresholdMs:0} ms, after the first {WarmUpSeconds:0} s, is saved to ProfilerCaptures/ and explained here. Frames while the Editor is paused, or unfocused without Run In Background, are skipped (Unity throttles them on purpose).");
    }

    private static void Watch()
    {
        if (!Enabled || !EditorApplication.isPlaying) return;

        if (_pendingProfilerFrame >= 0)
        {
            // The Profiler finishes a frame's data a frame or two after it ends.
            if (ProfilerDriver.lastFrameIndex >= _pendingProfilerFrame + 2) Analyse();
            return;
        }

        int frame = Time.frameCount;
        if (frame == _lastFrameCount) return;   // no game frame since the last editor tick
        _lastFrameCount = frame;

        // An unfocused Editor waits about 100 ms between frames, and a paused one steps by hand: neither is a spike.
        // With Run In Background the game runs unfocused at full rate, so those frames count.
        bool throttled = !InternalEditorUtility.isApplicationActive && !Application.runInBackground;
        if (throttled || EditorApplication.isPaused) return;
        float now = Time.realtimeSinceStartup;
        if (now - _playStartedAt < WarmUpSeconds || now - _lastCaptureAt < CooldownSeconds) return;

        float deltaMs = Time.unscaledDeltaTime * 1000f;
        if (deltaMs < ThresholdMs) return;

        if (!ProfilerDriver.enabled)
        {
            // Someone turned the Profiler off mid-session: say so, once, rather than miss spikes quietly.
            if (!_saidStopped) Debug.LogWarning($"Spike Catcher saw a {deltaMs:0} ms frame but the Profiler isn't recording (it was turned off), so it can't say where the time went. Re-enter Play to record again.");
            _saidStopped = true;
            return;
        }
        if (_captures >= MaxCapturesPerSession)
        {
            if (!_saidStopped) Debug.LogWarning($"Spike Catcher has saved {MaxCapturesPerSession} spikes this session and stops saving more, so the folder doesn't fill. Re-enter Play to catch more.");
            _saidStopped = true;
            return;
        }

        _pendingProfilerFrame = ProfilerDriver.lastFrameIndex;
        _pendingDeltaMs = deltaMs;
        _lastCaptureAt = now;
    }

    private static void Analyse()
    {
        int seenAt = _pendingProfilerFrame;
        _pendingProfilerFrame = -1;

        // The slow frame is the newest the Profiler had when it was seen, or one either side of it.
        int worst = -1;
        float worstMs = 0f;
        for (int f = Mathf.Max(ProfilerDriver.firstFrameIndex, seenAt - 3); f <= Mathf.Min(ProfilerDriver.lastFrameIndex, seenAt + 1); f++)
        {
            using HierarchyFrameDataView view = OpenFrame(f);
            if (view == null || !view.valid || view.frameTimeMs <= worstMs) continue;
            worst = f;
            worstMs = view.frameTimeMs;
        }
        if (worst < 0)
        {
            Debug.LogWarning($"Spike Catcher saw a {_pendingDeltaMs:0} ms frame, but the Profiler holds no frame data near it (frames {ProfilerDriver.firstFrameIndex} to {ProfilerDriver.lastFrameIndex}), so it can't say where the time went.");
            return;
        }

        _captures++;
        string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ProfilerCaptures"));
        Directory.CreateDirectory(folder);
        string stem = Path.Combine(folder, $"spike_{System.DateTime.Now:yyyy-MM-dd_HH-mm-ss}_frame{worst}");
        ProfilerDriver.SaveProfile(stem + ".data");

        string summary = Describe(worst, worstMs);
        File.WriteAllText(stem + ".txt", summary);
        Debug.LogWarning($"Spike Catcher: a {_pendingDeltaMs:0} ms frame (Profiler frame {worst}, {worstMs:0.0} ms). Saved {stem}.data; load it in the Profiler and select frame {worst}.\n{summary}");
    }

    private static HierarchyFrameDataView OpenFrame(int frame) => ProfilerDriver.GetHierarchyFrameDataView(
        frame, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnTotalTime, false);

    // Where the frame's time went: each sample over MinItemMs, nested as the Profiler's Hierarchy shows it, biggest
    // first, with its own time, calls and garbage, so the line where "total" stops shrinking and "self" is big is the culprit.
    private static string Describe(int frame, float frameMs)
    {
        var text = new StringBuilder();
        using HierarchyFrameDataView view = OpenFrame(frame);
        text.AppendLine($"Frame {frame}: {frameMs:0.0} ms on the main thread.");
        int lines = 0;
        var children = new List<int>();
        void Walk(int parent, int depth)
        {
            if (depth > MaxDepth) return;
            children.Clear();
            view.GetItemChildren(parent, children);   // already sorted by total time, biggest first
            var mine = new List<int>(children);
            foreach (int item in mine)
            {
                float total = view.GetItemColumnDataAsFloat(item, HierarchyFrameDataView.columnTotalTime);
                if (total < MinItemMs) continue;
                if (lines++ >= MaxLines)
                {
                    text.AppendLine("  ...");
                    return;
                }
                float self = view.GetItemColumnDataAsFloat(item, HierarchyFrameDataView.columnSelfTime);
                int calls = (int)view.GetItemColumnDataAsFloat(item, HierarchyFrameDataView.columnCalls);
                float gcKb = view.GetItemColumnDataAsFloat(item, HierarchyFrameDataView.columnGcMemory) / 1024f;
                text.Append(' ', depth * 2).AppendLine($"{view.GetItemName(item)}: {total:0.0} ms (self {self:0.0}), {calls} call{(calls == 1 ? "" : "s")}{(gcKb >= 1f ? $", {gcKb:0} KB garbage" : "")}");
                Walk(item, depth + 1);
            }
        }
        Walk(view.GetRootItemID(), 0);
        return text.ToString();
    }
}
