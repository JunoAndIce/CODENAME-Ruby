using NUnit.Framework;
using UnityEngine;

/// <summary>
/// SearchCoverage.LiesOnward, the filter on a lost fight's first claim (spec 2026-12-11-search-onward-after-hunt). In fight #7
/// (play-test 2026-12-11) an officer reached their way out, then walked back to where Ruby vanished to start searching. Their
/// first claim must carry on the way they were going instead. They stand at (0,0,10), going on north (+z).
/// </summary>
public class OnwardPickTests
{
    private static readonly Vector3 Them = new(0f, 0f, 10f);
    private static readonly Vector3 North = Vector3.forward;

    [Test]
    public void LiesOnward_AheadOfThem_IsTrue() => Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(0f, 0f, 14f), Them, North));

    [Test]
    public void LiesOnward_BehindThem_IsFalse() => Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0f, 0f, 7f), Them, North),
        "the ground they came over is behind them: going there is the walk back");

    [Test]
    public void LiesOnward_BesideThem_IsTrue() => Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(5f, 0f, 10f), Them, North));

    [Test]
    public void LiesOnward_HeightIgnored() => Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0f, 9f, 7f), Them, new Vector3(0f, -3f, 1f)),
        "a point's height and the heading's own height part don't count: only the flat offset against the flat heading");

    [Test]
    public void LiesOnward_NoHeading_IsTrue() => Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(0f, 0f, -4f), Them, Vector3.up),
        "a heading with no flat length gives no way on: every point counts");

    [Test]
    public void LiesOnward_StoppedShortOfHerSpot_PastItIsOnward()
    {
        // A Converge walking north to her spot at the origin stops Search Reach (1.5 m) short of it. "Away from where she
        // vanished" made only the ground they had crossed onward (review, 2026-12-11); their heading makes it the ground past her.
        Vector3 stopped = new(0f, 0f, -1.5f);
        Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(0f, 0f, 4f), stopped, North), "past her spot is onward");
        Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0f, 0f, -6f), stopped, North), "the way they came in is not");
    }
}
