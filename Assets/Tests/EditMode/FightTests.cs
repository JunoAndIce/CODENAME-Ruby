using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Fight, the state a fight keeps between the board's advances: who of its holders walks to where Ruby went down when
/// the pocket is found empty.
/// </summary>
public class FightTests
{
    [Test] public void TheEmptyPocketsLeadLastsUntilThePocketGoes()
    {
        var fight = new Fight(1, null);
        var lead = new GameObject("Lead").AddComponent<EnemyController>();
        fight.MarkPocketEmpty(lead);
        Assert.That(fight.PocketFoundEmpty, Is.True);
        Assert.That(fight.EmptyPocketLead, Is.SameAs(lead));
        fight.ClearPocket();
        Assert.That(fight.EmptyPocketLead, Is.Null);
        Object.DestroyImmediate(lead.gameObject);
    }
}
