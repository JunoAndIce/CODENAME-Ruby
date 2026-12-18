using UnityEngine;

/// <summary>
/// Knocked down, thrown or let go: the body is limp under physics. Once it settles, a survivor is
/// stood up where it lies and holds still for Get Up Time before the table sends it hunting.
/// Getting up, it's standing again, so a hard enough hit floors it once more.
/// </summary>
public class RagdollState : EnemyStateBase
{
    private Vector3 _launch;
    private bool _recovered;
    private float _getUpLeft;
    private float _getUpStart;

    public RagdollState(EnemyController enemy) : base(enemy) { }

    public override bool IsOverride => true;

    /// <summary>On its feet and done getting up. Read by the transition table.</summary>
    public bool GotUp => _recovered && _getUpLeft <= 0f;

    /// <summary>
    /// On its feet: getting up, or done and waiting for the table to send it hunting. GotUp flips
    /// in a physics step and the table moves on in the next Update, so a hit in between still meets
    /// a standing enemy, and has to be treated as one.
    /// </summary>
    public bool Standing => _recovered;

    /// <summary>
    /// How far through Get Up Time it is, 0 to 1, for the get-up clip. From the clock, not the countdown: the countdown
    /// moves in physics steps, and the clip scrubbed by it stepped at a high frame rate.
    /// </summary>
    public float GetUpProgress => !_recovered ? 0f
        : Enemy.GetUpTime <= 0f ? 1f
        : Mathf.Clamp01((Time.time - _getUpStart) / Enemy.GetUpTime);

    /// <summary>The next ragdoll tumbles, flying at this velocity.</summary>
    public void Launch(Vector3 velocity) => _launch = velocity;

    public override void Enter()
    {
        _recovered = false;
        Enemy.RagdollBody.Ragdoll(_launch);
    }

    public override void FixedTick()
    {
        if (!_recovered)
        {
            if (!Enemy.RagdollBody.IsSettled || Enemy.Health.IsDead) return;
            // Placed for the get-up that fits how the body lies, so the clip starts where the body is. No match (said by
            // the animator): stood up where it lies, facing as the root does, with a random clip.
            if (Enemy.Pose != null && Enemy.Pose.TryPlaceGetUp(out Vector3 at, out Quaternion facing)) Enemy.RagdollBody.Recover(at, facing);
            else Enemy.RagdollBody.Recover();
            _recovered = true;
            _getUpLeft = Enemy.GetUpTime;
            _getUpStart = Time.time;
        }

        if (GotUp) return;
        Enemy.Movement.Halt();   // stood up where the body lay: no slide left over from before they went down
        _getUpLeft -= Time.fixedDeltaTime;
    }

    /// <summary>Knocked down again while getting up: back to tumbling, at this velocity.</summary>
    public void Relaunch(Vector3 velocity)
    {
        _recovered = false;
        Enemy.RagdollBody.Ragdoll(velocity);
    }

    // Left before it was stood up: stand it up now. Grabbed mid-tumble, it stays limp and hangs on the chain instead.
    public override void Exit()
    {
        if (!_recovered && !Enemy.Health.IsDead && !Enemy.IsHeld) Enemy.RagdollBody.Recover();
    }
}
