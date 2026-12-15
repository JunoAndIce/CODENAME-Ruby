using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The hold's pure decisions (spec 2026-12-15-simple-hold), apart from the board so they can be tested on their own:
/// who leads the check when Hold Time runs out, how a running check stands, and whether a noise of hers is near the hold. FightBoard gathers what they need from
/// the members and acts on the answer.
/// </summary>
public static class HoldRules
{
    /// <summary>
    /// Where a running check stands. Running: the lead is still on their way. FoundEmpty: the squad's eyes have seen the
    /// whole pocket with her not on it, so the found-empty search already runs. Looked: the lead stands where she went
    /// down and nobody has her, which counts as checked even with ground still hidden. NewLead: the lead is out of the
    /// hold or their walk failed, and the next nearest takes over.
    /// </summary>
    public enum CheckEnd { Running, FoundEmpty, Looked, NewLead }

    /// <summary>
    /// The index of the shortest walk among those that can lead, -1 with none. Ties go to the lower index, so the pick
    /// doesn't flicker between two members with the same walk as the list is read again.
    /// </summary>
    public static int PickLead(IReadOnlyList<float> walks, IReadOnlyList<bool> canLead)
    {
        int lead = -1;
        for (int i = 0; i < walks.Count; i++)
        {
            if (!canLead[i]) continue;
            if (lead >= 0 && walks[i] >= walks[lead]) continue;
            lead = i;
        }
        return lead;
    }

    /// <summary>
    /// Whether a noise that places her is near the pocket: within reach (flat distance) of where she went down, or in the
    /// same room as it, so a noise across a big room still counts as near and one through a wall does not. Rooms are
    /// compared only when the pocket stands in one: with no room there, only reach counts.
    /// </summary>
    public static bool NoiseNearPocket(Vector3 noise, Vector3 fact, float reach, Room noiseRoom, Room factRoom)
    {
        if (VelocityUtil.FlatDistance(noise, fact) <= reach) return true;
        return factRoom != null && noiseRoom == factRoom;
    }

    /// <summary>
    /// How a check stands, in order: found empty first (its search is already under way, whatever the lead is doing), then
    /// a lead to replace (out of the hold, or their walk there failed), then the lead at the spot (looked), else running.
    /// A failed lead standing at the spot is still replaced: a walk that ended Blocked never stood there.
    /// </summary>
    public static CheckEnd JudgeCheck(bool foundEmpty, bool leadStillHolds, bool leadFailed, bool leadAtSpot)
    {
        if (foundEmpty) return CheckEnd.FoundEmpty;
        if (!leadStillHolds || leadFailed) return CheckEnd.NewLead;
        if (leadAtSpot) return CheckEnd.Looked;
        return CheckEnd.Running;
    }
}
