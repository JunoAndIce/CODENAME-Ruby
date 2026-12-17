using NUnit.Framework;

/// <summary>
/// Who stands puzzled on reaching what they came to search (SearchingState.PlaysConfusedOnArrival). Only one who lost a
/// fight and arrived without a step skips it: the holders round an empty pocket would otherwise all play it on one frame
/// with the one sent to where Ruby went down. Anyone else came to check something, even from a step away, and shows it.
/// </summary>
public class ConfusedOnArrivalTests
{
    [Test]
    public void OneWhoWalkedInStandsPuzzled() =>
        Assert.That(SearchingState.PlaysConfusedOnArrival(walkedIn: true, checksSpot: false, afterLostFight: false), Is.True);

    [Test]
    public void OneWhoHeardSomethingBesideThemStandsPuzzled() =>
        Assert.That(SearchingState.PlaysConfusedOnArrival(walkedIn: false, checksSpot: false, afterLostFight: false), Is.True);

    [Test]
    public void HolderWhoLostTheFightWithoutAStepGoesStraightOn() =>
        Assert.That(SearchingState.PlaysConfusedOnArrival(walkedIn: false, checksSpot: false, afterLostFight: true), Is.False);

    [Test]
    public void HolderWhoWalkedInAfterALostFightStandsPuzzled() =>
        Assert.That(SearchingState.PlaysConfusedOnArrival(walkedIn: true, checksSpot: false, afterLostFight: true), Is.True);

    [Test]
    public void OneSentToHerSpotAlwaysStandsPuzzled() =>
        Assert.That(SearchingState.PlaysConfusedOnArrival(walkedIn: false, checksSpot: true, afterLostFight: true), Is.True);
}
