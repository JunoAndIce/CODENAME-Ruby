using NUnit.Framework;
using UnityEngine;

/// <summary>
/// SearchCoverage.LiesOnward, the filter on a lost fight's first claim (spec 2026-12-11-search-onward-after-hunt). In fight #7
/// (play-test 2026-12-11) an officer reached their way out, then walked back to where Ruby vanished to start searching. Their
/// first claim must carry on away from the vanish point instead. Ruby vanished at the origin; they stand 10 m on.
/// </summary>
public class OnwardPickTests
{
    private static readonly Vector3 Them = new(0f, 0f, 10f);

    [Test]
    public void LiesOnward_AheadOfThem_IsTrue() => Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(0f, 0f, 14f), Them, Vector3.zero));

    [Test]
    public void LiesOnward_BehindThem_IsFalse() => Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0f, 0f, 7f), Them, Vector3.zero),
        "ground between them and the vanish point is behind them: going there is the walk back");

    [Test]
    public void LiesOnward_BesideThem_IsTrue() => Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(5f, 0f, 10f), Them, Vector3.zero));

    [Test]
    public void LiesOnward_HeightIgnored() => Assert.IsFalse(SearchCoverage.LiesOnward(new Vector3(0f, 9f, 7f), Them, new Vector3(0f, -3f, 0f)),
        "the vanish point carries her root's height and a point the floor's: only the flat offset counts");

    [Test]
    public void LiesOnward_StandingOnVanish_IsTrue() => Assert.IsTrue(SearchCoverage.LiesOnward(new Vector3(0f, 0f, -4f), new Vector3(0f, 0f, 0.05f), Vector3.zero),
        "with no way from the vanish point to them there is no onward: every point counts");
}
