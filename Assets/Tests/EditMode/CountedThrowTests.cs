using NUnit.Framework;

/// <summary>
/// EnemyMemory's list of throws an enemy has already counted toward their distraction limit (spec
/// 2026-12-11-count-a-throw-once-design). In the play-test of 2026-12-11 one throw of Ruby's provoked Enemy (3) on its own:
/// two of its thuds and the sight of the corpse each counted. One throw is one provocation.
/// </summary>
public class CountedThrowTests
{
    private const float Memory = 15f;

    [Test]
    public void SameThrowIsCountedOnce()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowCounted(7, 1f);
        Assert.IsTrue(memory.HasCountedThrow(7, 2f, Memory));
    }

    [Test]
    public void NewThrowIsNotCounted()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowCounted(7, 1f);
        Assert.IsFalse(memory.HasCountedThrow(8, 2f, Memory), "a new throw, even of the same corpse, counts again");
    }

    [Test]
    public void NoThrowNeverMatches()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowCounted(0, 1f);
        Assert.IsFalse(memory.HasCountedThrow(0, 2f, Memory), "0 is a gunshot or a body with no record: never one throw");
    }

    [Test]
    public void ForgottenAfterMemory()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowCounted(7, 1f);
        Assert.IsFalse(memory.HasCountedThrow(7, 16.5f, Memory));
    }

    [Test]
    public void KeptThroughClearDistractions()
    {
        var memory = new EnemyMemory();
        memory.NoteThrowCounted(7, 1f);
        memory.ClearDistractions();
        Assert.IsTrue(memory.HasCountedThrow(7, 2f, Memory), "the throw that provoked them must not count again");
    }
}
