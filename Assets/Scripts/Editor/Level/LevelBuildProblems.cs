using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// What the last build of each group couldn't make as drawn. Only a build can say, so this outlives a script reload:
/// otherwise the whole level would be built again after every one, just to ask.
/// </summary>
internal sealed class LevelBuildProblems : ScriptableSingleton<LevelBuildProblems>
{
    [Serializable]
    private struct Entry
    {
        public LevelGroups Group;
        public List<LevelProblem> Problems;
    }

    [SerializeField] private LevelPlan _plan;
    // By group, so rebuilding the items doesn't forget what was wrong with the enemies. None holds what's wrong with the scene.
    [SerializeField] private List<Entry> _entries = new();

    public IEnumerable<LevelProblem> All => _entries.SelectMany(entry => entry.Problems);

    public bool Knows(LevelPlan plan, LevelGroups group) => _plan == plan && _entries.Any(entry => entry.Group == group);

    /// <summary>Forgets another plan's problems.</summary>
    public void StartOn(LevelPlan plan)
    {
        if (_plan != plan) _entries.Clear();
        _plan = plan;
    }

    public void Set(LevelGroups group, List<LevelProblem> problems)
    {
        _entries.RemoveAll(entry => entry.Group == group);
        _entries.Add(new Entry { Group = group, Problems = problems });
    }
}
