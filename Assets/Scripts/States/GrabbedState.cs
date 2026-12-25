/// <summary>
/// Held by the player's rope, hung limp from their capsule (IRagdollBody.Hold). The AI is suspended (this state steers nothing), but the capsule
/// stays dynamic: the tether solver moves its host by writing velocity, and a kinematic body
/// silently ignores assigned velocity, so the enemy would hang frozen in place instead of being
/// dragged when the player walks off at full chain length. Leaves on a throw (Release → Ragdoll),
/// a drop (IGrabbable.Released), or death.
/// </summary>
public class GrabbedState : EnemyStateBase
{
    public GrabbedState(EnemyController enemy) : base(enemy) { }

    public override bool IsOverride => true;

    // Stop the walk dead, slide and all, so leftover speed doesn't drift into the grab; from here the rope and
    // physics own the body.
    public override void Enter()
    {
        Enemy.Movement.Halt();
        Enemy.RagdollBody.Hold();   // limp, hung from the capsule the chain holds
    }
}
