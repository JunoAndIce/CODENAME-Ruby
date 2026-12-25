using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// The tether weighs its host whole (Weight.MassOf): a downed enemy's capsule carries 2% of their weight while the
// ragdoll carries the rest, and weighed by the capsule's Rigidbody the chain dragged a 40 kg enemy as if they weighed
// under a kilo.
public class HeldWeightTests
{
    [Test]
    public void TheDragFractionReadsTheHostsWholeWeight()
    {
        using var rig = new TetherRig(hostKg: 0.8f, distance: 3f, prepareHost: host =>
        {
            var weight = new SerializedObject(host.AddComponent<Weight>());
            weight.FindProperty("_class").enumValueIndex = System.Array.IndexOf(System.Enum.GetNames(typeof(WeightClass)), nameof(WeightClass.Custom));
            weight.FindProperty("_customKg").floatValue = 40f;
            weight.ApplyModifiedPropertiesWithoutUndo();   // OnValidate: the Weight takes 40 kg
            host.GetComponent<Rigidbody>().mass = 0.8f;    // the capsule's share while the bones carry the rest
        });
        Assert.That(Weight.MassOf(rig.Host), Is.EqualTo(40f), "the rig didn't give the host its whole weight");
        Assert.That(rig.Tether.DragFraction, Is.EqualTo(PushLimit.Share(40f, TetherRig.RubyKg)).Within(1e-4f));
    }

    // A rig whose setup throws never reaches Dispose; left in Script mode, physics stopped stepping in Play for good.
    [Test]
    public void ARigThatFailsToBuildHandsPhysicsBack()
    {
        SimulationMode before = Physics.simulationMode;
        try
        {
            Assert.Throws<System.InvalidOperationException>(() =>
                new TetherRig(hostKg: 1f, distance: 3f, prepareHost: _ => throw new System.InvalidOperationException("setup fails")));
            Assert.That(Physics.simulationMode, Is.EqualTo(before));
        }
        finally
        {
            Physics.simulationMode = before;
        }
    }
}
