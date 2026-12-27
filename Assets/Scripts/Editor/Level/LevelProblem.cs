using System;
using UnityEngine;

public enum Severity { Error, Warning, Note }

/// <summary>One thing wrong with a level, or not in the game yet, and where it is.</summary>
[Serializable]
public struct LevelProblem
{
    public Severity Severity;
    public string Message;
    public Vector3 Where;

    public LevelProblem(Severity severity, string message, Vector3 where)
    {
        Severity = severity;
        Message = message;
        Where = where;
    }

    public override string ToString() => $"{Severity}: {Message}";
}
