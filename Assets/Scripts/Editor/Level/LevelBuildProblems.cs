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
    // In the plan's order, and empty where one couldn't be built. The scene can't tell: what stands on a table is under it there.
    [SerializeField] private List<string> _itemNames = new();

    public IEnumerable<LevelProblem> All => _entries.SelectMany(entry => entry.Problems);

    public bool Knows(LevelPlan plan, LevelGroups group) => _plan == plan && _entries.Any(entry => entry.Group == group);

    /// <summary>Forgets another plan's problems.</summary>
    public void StartOn(LevelPlan plan)
    {
        if (_plan != plan)
        {
            _entries.Clear();
            _itemNames.Clear();
        }
        _plan = plan;
    }

    /// <summary>What the built item was called, for each of the plan's.</summary>
    public void NameItems(IEnumerable<string> names) => _itemNames = names.ToList();

    /// <summary>What an item of the plan is called in the scene, or null when it isn't there.</summary>
    public string ItemName(LevelPlan plan, int index) =>
        _plan == plan && index < _itemNames.Count && _itemNames[index].Length > 0 ? _itemNames[index] : null;

    public void Set(LevelGroups group, List<LevelProblem> problems)
    {
        _entries.RemoveAll(entry => entry.Group == group);
        _entries.Add(new Entry { Group = group, Problems = problems });
    }
}
