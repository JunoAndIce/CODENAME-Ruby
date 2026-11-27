using UnityEngine;

/// <summary>
/// Anything GridNavigator can walk over a PathGrid: it plans, the agent moves. Steering stays with
/// the agent so each kind of character keeps its own movement rules (facing, velocity scheme).
/// </summary>
public interface IPathAgent
{
    /// <summary>The body being moved; its position is where planning starts.</summary>
    Rigidbody Body { get; }

    /// <summary>Seconds without getting closer before a move counts as blocked.</summary>
    float StuckTime { get; }

    /// <summary>
    /// How their routes treat props right now. GridNavigator reads it at the top of every move and
    /// decision, and drops whatever it planned under another rule.
    /// </summary>
    PropRule PropRule { get; }

    /// <summary>
    /// Steer one physics step toward target. mustReach is true when the target is a point they must
    /// actually reach (a goal on a clear line, a route corner, a field's last step into the goal
    /// cell) and false for any other flow-field step, which rolls ahead every step and can't be
    /// orbited. stopIn is how far along the path the walk ends, for an agent that brakes to stop there
    /// rather than at whatever corner it is steering at; infinity when the navigator can't say (a
    /// flow-field step short of the goal cell, whose path length it doesn't track).
    /// </summary>
    void MoveToward(Vector3 target, float speed, bool mustReach, float stopIn);

    void Stop();
}
