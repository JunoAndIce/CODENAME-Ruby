using UnityEngine;

/// <summary>
/// Anything GridNavigator can walk over a PathGrid: the navigator plans, the agent moves. Steering stays with the agent so
/// each kind of character keeps its own movement rules (facing, speed up and slow down, pushing).
/// </summary>
public interface IPathAgent
{
    /// <summary>The body being moved; its position is where planning starts.</summary>
    Rigidbody Body { get; }

    /// <summary>How their routes treat props right now. The navigator reads it on every move.</summary>
    PropRule PropRule { get; }

    /// <summary>Seconds a walk may go without getting closer before the navigator calls it blocked.</summary>
    float StuckTime { get; }

    /// <summary>
    /// Steer one physics step toward `target`. mustReach is true for a point they must actually reach (a goal on a clear
    /// line, a field's last step into the goal cell) and false for any other field step, which rolls ahead every step and
    /// can't be orbited. stopIn is how far along the path the walk ends, so they can brake to stop there; infinity when the
    /// navigator can't say.
    /// </summary>
    void MoveToward(Vector3 target, float speed, bool mustReach, float stopIn);

    /// <summary>Stop walking.</summary>
    void Stop();
}
