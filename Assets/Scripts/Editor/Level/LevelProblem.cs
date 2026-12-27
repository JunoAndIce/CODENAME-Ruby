using UnityEngine;

public enum Severity { Error, Warning, Note }

/// <summary>One thing wrong with a level, or not in the game yet, and where it is.</summary>
public readonly struct LevelProblem
{
    public readonly Severity Severity;
    public readonly string Message;
    public readonly Vector3 Where;

    public LevelProblem(Severity severity, string message, Vector3 where)
    {
        Severity = severity;
        Message = message;
        Where = where;
    }

    public override string ToString() => $"{Severity}: {Message}";
}
