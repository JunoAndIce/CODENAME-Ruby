using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// The path grid's static bake and its props, on small built floors: 0.25 m cells and a 0.35 m agent radius unless a test says otherwise.
/// The test floor is 20 m across and centred on a cell corner, so cell centres sit at odd multiples of 0.125 m from its
/// centre.
/// </summary>
public class PathGridTests
{
    private static readonly PropRule[] Rules = { PropRule.Careful, PropRule.Forceful };

    // A body stands at the cell's centre: walkable, and not tight (tight cells stand at a fit point instead).
    private static bool CentreOpen(PathGrid grid, Vector2Int cell, PropRule rule)
        => grid.IsWalkable(cell, rule) && !grid.IsTight(cell, rule);

    // For tests that check every log: with the debug define on, the bake logs a line of its own.
    private static void BakeExpectingItsLog(TestFloor floor)
    {
#if RUBY_DEBUG_LOGS
        LogAssert.Expect(LogType.Log, new Regex("baked"));
#endif
        floor.Bake();
    }

    [Test]
    public void OpenFloorIsWalkable()
    {
        using var floor = new TestFloor();
        floor.Bake();

        Vector2Int centre = floor.CellAt(0f, 0f);
        foreach (PropRule rule in Rules)
            Assert.IsTrue(floor.Grid.IsWalkable(centre, rule), $"{rule}: the open floor's centre cell isn't walkable");
    }

    [Test]
    public void WallBlocksTheCellsUnderIt()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 2f, 2f);
        floor.Bake();

        Assert.IsFalse(floor.Grid.IsWalkable(floor.CellAt(0f, 0f), PropRule.Careful), "the cell under the wall is walkable");
        Assert.IsTrue(floor.Grid.IsWalkable(floor.CellAt(3f, 0f), PropRule.Careful), "a cell 3 m from the wall isn't walkable");
    }

    [Test]
    public void WallKeepsAgentRadiusClear()
    {
        using var floor = new TestFloor();
        floor.Wall(-0.925f, 0f, 2f, 4f);   // its face at x = 0.075
        floor.Bake();

        // The cell centred at x = 0.375 is 0.3 m from the face, inside the radius: a body can't stand at its centre.
        Assert.IsFalse(CentreOpen(floor.Grid, floor.CellAt(0.375f, 0.125f), PropRule.Careful), "a centre 0.3 m from the wall is open");
        // The one at x = 0.625 is 0.55 m away.
        Assert.IsTrue(CentreOpen(floor.Grid, floor.CellAt(0.625f, 0.125f), PropRule.Careful), "a centre 0.55 m from the wall isn't open");
    }

    [Test]
    public void GapOfPointEightMetresOpensAsTight()
    {
        using var floor = new TestFloor();
        // Faces at x = ±0.4, so a 0.7 m body fits only with its centre within 0.05 m of x = 0, between two cell centres.
        floor.Wall(-1.4f, 0f, 2f, 6f);
        floor.Wall(1.4f, 0f, 2f, 6f);
        floor.Bake();

        bool found = false;
        foreach (float x in new[] { -0.375f, -0.125f, 0.125f, 0.375f })
        {
            Vector2Int cell = floor.CellAt(x, 0.125f);
            if (!floor.Grid.IsWalkable(cell, PropRule.Careful)) continue;
            Assert.IsTrue(floor.Grid.IsTight(cell, PropRule.Careful), $"the gap cell at x = {x} is open at its centre");
            float offMiddle = Mathf.Abs(floor.Grid.StandPoint(cell, PropRule.Careful).x - TestFloor.Origin.x);
            Assert.LessOrEqual(offMiddle, 0.06f, $"the gap cell at x = {x} stands {offMiddle} m off the gap's middle");
            found = true;
        }
        Assert.IsTrue(found, "no cell in the 0.8 m gap is walkable");
    }

    [Test]
    public void GapUnderPointSevenStaysShut()
    {
        using var floor = new TestFloor();
        floor.Wall(-1.325f, 0f, 2f, 6f);   // faces at x = ±0.325: a 0.65 m gap for a 0.7 m body
        floor.Wall(1.325f, 0f, 2f, 6f);
        floor.Bake();

        foreach (float x in new[] { -0.375f, -0.125f, 0.125f, 0.375f })
            Assert.IsFalse(floor.Grid.IsWalkable(floor.CellAt(x, 0.125f), PropRule.Careful), $"the gap cell at x = {x} is walkable");
    }

    [Test]
    public void CorridorMiddleCostsNothing()
    {
        using var floor = new TestFloor();
        floor.Wall(-1.5f, 0f, 1f, 10f);   // inner faces at x = ±1: a 2 m corridor, 10 m long
        floor.Wall(1.5f, 0f, 1f, 10f);
        floor.Bake();

        Assert.AreEqual(0, floor.Grid.WallPenalty(floor.CellAt(0.125f, 0.125f), PropRule.Careful), "the corridor's middle line pays the wall penalty");
        Vector2Int beside = floor.CellAt(0.625f, 0.125f);   // the last open centre before the wall
        Assert.IsTrue(CentreOpen(floor.Grid, beside, PropRule.Careful), "the cell beside the wall isn't open");
        Assert.Greater(floor.Grid.WallPenalty(beside, PropRule.Careful), 0, "the cell beside the wall pays no penalty");
    }

    [Test]
    public void OpenRoomKeepsTheMargin()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 2f, 2f);   // its face at x = 1
        floor.Bake();

        // Walk out from the face to the first walkable cell: the wall's walkable edge.
        float edge = 1.125f;
        while (!floor.Grid.IsWalkable(floor.CellAt(edge, 0.125f), PropRule.Careful)) edge += 0.25f;

        Assert.Greater(floor.Grid.WallPenalty(floor.CellAt(edge + 0.25f, 0.125f), PropRule.Careful), 0, "a cell 0.25 m out from the walkable edge pays no penalty");
        Assert.AreEqual(0, floor.Grid.WallPenalty(floor.CellAt(edge + 2f, 0.125f), PropRule.Careful), "a cell 2 m out from the walkable edge pays the penalty");
    }

    [Test]
    public void PointOutsideTheHeightBandIsNotCovered()
    {
        using var floor = new TestFloor();
        floor.Bake();

        Assert.IsTrue(floor.Grid.Covers(floor.At(0f, 0f) + Vector3.up * 1f), "a point 1 m up isn't covered");
        Assert.IsFalse(floor.Grid.Covers(floor.At(0f, 0f) + Vector3.up * 4f), "a point 4 m up, over the 3 m band, is covered");
    }

    [Test]
    public void DynamicBodiesDoNotBlockButKinematicOnesDo()
    {
        using var floor = new TestFloor();
        floor.Crate(-3f, 0f, 1f, kinematic: false);
        floor.Crate(3f, 0f, 1f, kinematic: true);
        floor.Bake();

        Assert.IsTrue(floor.Grid.IsWalkable(floor.CellAt(-2.875f, 0.125f), PropRule.Careful), "a dynamic crate blocked the bake");
        Assert.IsFalse(floor.Grid.IsWalkable(floor.CellAt(3.125f, 0.125f), PropRule.Careful), "a kinematic crate didn't block the bake");
    }

    // The bake skips whole blocks of cells with nothing static near them. Skipping must never change an answer: every
    // cell's centre reads exactly what IsOpenSpot says there, on a floor with walls in some blocks, none in others, one
    // across a block's edge, and bodies the bake must tell apart.
    [Test]
    public void CulledBakeMatchesIsOpenSpot()
    {
        using var floor = new TestFloor();
        floor.Wall(-6.1f, -4.3f, 3.3f, 0.4f);
        floor.Wall(2f, 2f, 0.3f, 5.7f);     // across the block edge at x = 2
        floor.Wall(7.2f, -7.9f, 1.1f, 1.1f);
        floor.Wall(-1.4f, 6f, 2f, 6f);
        floor.Wall(1.4f, 6f, 2f, 6f);       // a 0.8 m gap with the one before
        floor.Crate(-5f, 5f, 1f, kinematic: false);
        floor.Crate(5f, -2f, 1f, kinematic: true);
        floor.Bake();

        int mismatches = 0;
        string first = null;
        for (int z = 0; z < 80; z++)
        {
            for (int x = 0; x < 80; x++)
            {
                var cell = new Vector2Int(x, z);
                bool expected = floor.Grid.IsOpenSpot(floor.Grid.CellToWorld(cell));
                if (CentreOpen(floor.Grid, cell, PropRule.Careful) == expected) continue;
                mismatches++;
                first ??= $"cell {cell}: the bake says {(expected ? "blocked" : "open")}, IsOpenSpot says {(expected ? "open" : "blocked")}";
            }
        }
        Assert.AreEqual(0, mismatches, first);
    }

    // Every index, footprint and test keeps the layout the grid baked with: an Inspector edit in Play would otherwise
    // re-lay the cells under marks props had already made.
    [Test]
    public void LayoutHoldsFromTheBake()
    {
        using var floor = new TestFloor();
        floor.Wall(-5f, 0f, 1f, 1f);   // its face at x = -4.5
        floor.Bake();
        Vector2Int cell = floor.CellAt(1.125f, 0.125f);
        Vector3 centre = floor.Grid.CellToWorld(cell);

        var settings = new SerializedObject(floor.Grid);
        settings.FindProperty("_cellSize").floatValue = 0.5f;
        settings.FindProperty("_agentRadius").floatValue = 0.6f;
        settings.ApplyModifiedPropertiesWithoutUndo();

        Assert.AreEqual(0.25f, floor.Grid.CellSize, "Cell Size is read live");
        Assert.AreEqual(centre, floor.Grid.CellToWorld(cell), "the cell moved");
        Assert.IsTrue(floor.Grid.IsOpenSpot(floor.At(-4f, 0f)), "a spot 0.5 m off the wall closed: Agent Radius is read live");
    }

    // A body is never shorter than two radii, so with Agent Height under Floor Clearance plus two radii it still spans
    // 0.1 to 0.8 m. Every static test must use that one band: the test-point check once used Agent Height alone, missed a
    // shelf just above it, and opened the blocked cell under the shelf as tight.
    [Test]
    public void ShelfJustAboveALowAgentStillBlocks()
    {
        using var floor = new TestFloor();
        var settings = new SerializedObject(floor.Grid);
        settings.FindProperty("_agentHeight").floatValue = 0.7f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        floor.Block(0f, 0f, 2f, 2f, 0.72f, 0.78f);
        floor.Bake();

        Vector2Int cell = floor.CellAt(0.125f, 0.125f);
        Assert.IsFalse(floor.Grid.IsOpenSpot(floor.Grid.CellToWorld(cell)), "the shelf doesn't block the spot under it");
        Assert.IsFalse(floor.Grid.IsWalkable(cell, PropRule.Careful), "the cell under the shelf opened");
    }

    // Props. Heavy is at or over the grid's 20 kg Shove Limit.

    [Test]
    public void RestingPropBlocksUnderCareful()
    {
        using var floor = new TestFloor();
        floor.Bake();
        GridObstacle prop = floor.Prop(0f, 0f, 1f, 1f, 30f);
        prop.MarkNow(0f);

        Vector2Int centre = floor.CellAt(0f, 0f);
        foreach (PropRule rule in Rules)
            Assert.IsFalse(floor.Grid.IsWalkable(centre, rule), $"{rule}: the cell under a resting 30 kg prop is walkable");
    }

    [Test]
    public void LightPropIsShoveCostUnderForceful()
    {
        using var floor = new TestFloor();
        floor.Bake();
        floor.Prop(0f, 0f, 1f, 1f, 10f).MarkNow(0f);

        Vector2Int centre = floor.CellAt(0f, 0f);
        Assert.IsFalse(floor.Grid.IsWalkable(centre, PropRule.Careful), "Careful: the cell under a light prop is walkable");
        Assert.IsTrue(floor.Grid.IsWalkable(centre, PropRule.Forceful), "Forceful: the cell under a light prop is blocked");
        Assert.Greater(floor.Grid.Layer(PropRule.Forceful).Shove[floor.Grid.Index(centre)], 0, "Forceful: the light prop's cell costs no shove");
    }

    [Test]
    public void SkinIsACostNotAWall()
    {
        using var floor = new TestFloor();
        floor.Bake();
        // Faces 0.45 m either side of the cell centre at x = 0.125: past the 0.35 m radius, inside its 0.15 m skin.
        floor.Prop(-0.825f, 0.125f, 1f, 1f, 30f).MarkNow(0f);
        floor.Prop(1.075f, 0.125f, 1f, 1f, 30f).MarkNow(0f);

        Vector2Int middle = floor.CellAt(0.125f, 0.125f);
        Assert.IsTrue(floor.Grid.IsWalkable(middle, PropRule.Careful), "the skin closed the gap");
        Assert.Greater(floor.Grid.Layer(PropRule.Careful).Skin[floor.Grid.Index(middle)], 0, "the gap's middle isn't in the skin");
    }

    [Test]
    public void OverlappingPropsKeepSharedCellsBlocked()
    {
        using var floor = new TestFloor();
        floor.Bake();
        GridObstacle first = floor.Prop(0f, 0f, 1f, 1f, 30f);
        GridObstacle second = floor.Prop(0.5f, 0f, 1f, 1f, 30f);
        first.MarkNow(0f);
        second.MarkNow(0f);
        Vector2Int shared = floor.CellAt(0.375f, 0.125f);

        first.gameObject.SetActive(false);
        Assert.IsFalse(floor.Grid.IsWalkable(shared, PropRule.Careful), "one prop leaving freed a cell the other still covers");
        second.gameObject.SetActive(false);
        Assert.IsTrue(floor.Grid.IsWalkable(shared, PropRule.Careful), "the cell stayed blocked with both props gone");
    }

    [Test]
    public void DisabledPropUnmarks()
    {
        using var floor = new TestFloor();
        floor.Bake();
        GridObstacle prop = floor.Prop(0f, 0f, 1f, 1f, 30f);
        prop.MarkNow(0f);
        Assert.IsTrue(prop.IsMarked, "the resting prop didn't mark");

        prop.gameObject.SetActive(false);
        Assert.IsFalse(prop.IsMarked, "the disabled prop is still marked");
        Assert.IsTrue(floor.Grid.IsWalkable(floor.CellAt(0f, 0f), PropRule.Careful), "the disabled prop's cell is still blocked");
    }

    [Test]
    public void PropOffEveryGridWarnsOnce()
    {
        using var floor = new TestFloor();
        BakeExpectingItsLog(floor);
        GridObstacle prop = floor.Prop(50f, 0f, 1f, 1f, 30f);   // off the 20 m floor

        LogAssert.Expect(LogType.Warning, new Regex("rests on no PathGrid"));
        prop.MarkNow(0f);
        prop.MarkNow(0f);
        LogAssert.NoUnexpectedReceived();
    }

    // A prop whose colliders are all triggers or switched off has nothing to mark: it says so, once.
    [Test]
    public void PropWithNoSolidColliderWarnsOnce()
    {
        using var floor = new TestFloor();
        BakeExpectingItsLog(floor);
        GridObstacle prop = floor.Prop(0f, 0f, 1f, 1f, 30f);
        prop.GetComponent<Collider>().isTrigger = true;

        LogAssert.Expect(LogType.Warning, new Regex("no solid collider"));
        prop.MarkNow(0f);
        prop.MarkNow(0f);
        LogAssert.NoUnexpectedReceived();
        Assert.IsFalse(prop.IsMarked, "a prop with nothing solid counts as marked");
    }

    [Test]
    public void FlatPropStillBlocks()
    {
        using var floor = new TestFloor();
        floor.Bake();
        floor.Prop(0f, 0f, 1f, 1f, 30f, height: 0.06f).MarkNow(0f);   // under Floor Clearance, like a table on its top

        Assert.IsFalse(floor.Grid.IsWalkable(floor.CellAt(0f, 0f), PropRule.Careful), "a prop lying flat doesn't block");
    }

    [Test]
    public void MarkingBumpsOnlyTheChangedRulesVersion()
    {
        using var floor = new TestFloor();
        floor.Bake();
        GridObstacle prop = floor.Prop(0f, 0f, 1f, 1f, 10f);
        prop.GetComponent<Rigidbody>().linearVelocity = new Vector3(1f, 0f, 0f);   // over the 0.2 m/s Rest Speed
        prop.MarkNow(0f);
        int careful = floor.Grid.VersionFor(PropRule.Careful), forceful = floor.Grid.VersionFor(PropRule.Forceful);

        prop.transform.position += new Vector3(0.2f, 0f, 0f);   // past half a cell, so it re-marks
        Physics.SyncTransforms();
        prop.MarkNow(0f);

        Assert.Greater(floor.Grid.VersionFor(PropRule.Forceful), forceful, "a light prop on the move didn't bump Forceful");
        Assert.AreEqual(careful, floor.Grid.VersionFor(PropRule.Careful), "a light prop on the move bumped Careful");
    }

    // ---- route data: the snap, step costs and their caches, connected areas, clearance ------------------------------

    [Test]
    public void SnapNeverCrossesAWall()
    {
        using var floor = new TestFloor();
        // A wall holding the cell centre at x = -0.125, and a thin one further out that holds no centre but closes the
        // near side's gap: the nearest walkable ground by rings is across the thick wall, the nearest reachable is not.
        floor.Wall(-0.125f, 0f, 0.25f, 10f);
        floor.Wall(-0.95f, 0f, 0.1f, 10f);
        floor.Bake();

        Vector2Int start = floor.CellAt(-0.3f, 0.125f);
        Assert.IsFalse(floor.Grid.IsWalkable(start, PropRule.Careful), "the start cell should be blocked by the wall beside it");
        Assert.IsTrue(floor.Grid.NearestWalkable(start, 6, PropRule.Careful, out Vector2Int found), "nothing walkable reached");
        Assert.Less(floor.Grid.CellToWorld(found).x, TestFloor.Origin.x, "the snap went through the wall");
    }

    [Test]
    public void StepCostChargesSkinAndShove()
    {
        using var floor = new TestFloor();
        floor.Bake();
        floor.Prop(-3f, 0.125f, 1f, 1f, 30f).MarkNow(0f);
        floor.Prop(3f, 0.125f, 1f, 1f, 10f).MarkNow(0f);
        PathGrid grid = floor.Grid;

        // 0.375 m off the heavy prop's face at x = -2.5: past the radius, inside the skin.
        Vector2Int skin = floor.CellAt(-2.125f, 0.125f);
        Assert.Greater(grid.Layer(PropRule.Careful).Skin[grid.Index(skin)], 0, "the cell isn't in the heavy prop's skin");
        Assert.AreEqual(grid.WallPenalty(skin, PropRule.Careful) + 60, grid.StepCost(skin, PropRule.Careful), "skin should cost Prop Skin Cost");

        Vector2Int shove = floor.CellAt(3.125f, 0.125f);
        Assert.AreEqual(grid.WallPenalty(shove, PropRule.Forceful) + 30, grid.StepCost(shove, PropRule.Forceful), "a light prop's core should cost Shove Cost");
        Assert.IsFalse(grid.IsWalkable(floor.CellAt(-3.125f, 0.125f), PropRule.Forceful), "the heavy prop's core is walkable under Forceful");
    }

    [Test]
    public void StepCachesFollowAProp()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 3f, 6f, 0.5f);
        floor.Bake();
        PathGrid grid = floor.Grid;
        var bakedMoves = new System.Collections.Generic.Dictionary<PropRule, byte[]>();
        var bakedCosts = new System.Collections.Generic.Dictionary<PropRule, int[]>();
        foreach (PropRule rule in Rules)
        {
            bakedMoves[rule] = (byte[])grid.Layer(rule).Moves.Clone();
            bakedCosts[rule] = (int[])grid.Layer(rule).StepCosts.Clone();
        }

        GridObstacle prop = floor.Prop(0f, 1.5f, 1f, 1f, 30f);
        prop.MarkNow(0f);
        foreach (PropRule rule in Rules) AssertCachesMatch(floor, rule, "with the prop marked");

        prop.gameObject.SetActive(false);
        foreach (PropRule rule in Rules)
        {
            CollectionAssert.AreEqual(bakedMoves[rule], grid.Layer(rule).Moves, $"{rule}: moves differ from the bake's after unmarking");
            CollectionAssert.AreEqual(bakedCosts[rule], grid.Layer(rule).StepCosts, $"{rule}: step costs differ from the bake's after unmarking");
        }
    }

    // Every cached move and step cost within 3 m of the floor's middle against what the grid answers fresh.
    private static void AssertCachesMatch(TestFloor floor, PropRule rule, string when)
    {
        PathGrid grid = floor.Grid;
        PropLayer layer = grid.Layer(rule);
        for (float z = -3f; z <= 3f; z += 0.25f)
        {
            for (float x = -3f; x <= 3f; x += 0.25f)
            {
                Vector2Int cell = floor.CellAt(x + 0.125f, z + 0.125f);
                int index = grid.Index(cell);
                int moves = 0;
                for (int k = 0; k < 8; k++)
                    if (grid.CanStep(cell, PathGrid.Steps[k], rule)) moves |= 1 << k;
                Assert.AreEqual(moves, layer.Moves[index], $"{rule} {when}: cached moves at {cell} are stale");
                int cost = grid.WallPenalty(cell, rule) + (layer.Skin[index] > 0 ? 60 : 0) + (layer.Shove[index] > 0 ? 30 : 0);
                Assert.AreEqual(cost, layer.StepCosts[index], $"{rule} {when}: cached step cost at {cell} is stale");
            }
        }
    }

    [Test]
    public void WalledOffCellsAreDifferentAreas()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 2.25f, 5f, 0.5f);
        floor.Wall(0f, -2.25f, 5f, 0.5f);
        floor.Wall(-2.25f, 0f, 0.5f, 5f);
        floor.Wall(2.25f, 1.625f, 0.5f, 1.75f);
        floor.Wall(2.25f, -1.625f, 0.5f, 1.75f);
        floor.Bake();
        GridObstacle door = floor.Prop(2.25f, 0f, 0.5f, 1.5f, 30f);
        door.MarkNow(0f);
        PathGrid grid = floor.Grid;
        int inside = grid.Index(floor.CellAt(0.125f, 0.125f)), outside = grid.Index(floor.CellAt(6.125f, 0.125f));

        Assert.IsFalse(grid.SameArea(inside, outside, PropRule.Careful), "the prop in the doorway should seal the room");
        door.gameObject.SetActive(false);
        Assert.IsTrue(grid.SameArea(inside, outside, PropRule.Careful), "with the doorway clear the room should join the floor");
    }

    [Test]
    public void SkinReadsClearanceOne()
    {
        using var floor = new TestFloor();
        var settings = new SerializedObject(floor.Grid);
        settings.FindProperty("_propSkin").floatValue = 1f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        floor.Bake();
        floor.Prop(0f, 0.125f, 1f, 1f, 30f).MarkNow(0f);
        PathGrid grid = floor.Grid;

        // 0.875 m off the face at x = 0.5: two cells clear of the core, and inside the 1 m skin.
        Vector2Int cell = floor.CellAt(1.375f, 0.125f);
        int index = grid.Index(cell);
        Assert.Greater(grid.Layer(PropRule.Careful).Skin[index], 0, "the cell isn't in the skin");
        Assert.Greater(grid.Layer(PropRule.Careful).Clearance[index], 1, "the cell's raw clearance should be more than 1");
        Assert.AreEqual(1, grid.Clearance(cell, PropRule.Careful), "skin should read clearance 1");
    }

    // ---- lines, real shapes and jams --------------------------------------------------------------------------------

    [Test]
    public void LineSkipsTheStartCell()
    {
        using var floor = new TestFloor();
        floor.Wall(-0.5f, 0f, 1f, 6f);   // its face at x = 0
        floor.Bake();
        Assert.IsFalse(floor.Grid.IsWalkable(floor.CellAt(0.05f, 0.125f), PropRule.Careful), "the start should stand in a blocked cell");
        Assert.IsTrue(floor.Grid.HasLineOfSight(floor.At(0.05f, 0.125f), floor.At(3f, 0.125f), 1, PropRule.Careful),
            "a line away from the wall should pass though its start cell is blocked");
    }

    [Test]
    public void LineCantSqueezeThroughACorner()
    {
        using var floor = new TestFloor(agentRadius: 0.05f);
        floor.Wall(-0.5f, -0.5f, 1f, 1f);
        floor.Wall(0.5f, 0.5f, 1f, 1f);
        floor.Bake();
        Assert.IsTrue(floor.Grid.IsWalkable(floor.CellAt(0.125f, -0.125f), PropRule.Careful), "the cells off the walls' corner should be open");
        Assert.IsFalse(floor.Grid.HasLineOfSight(floor.At(-1f, 1f), floor.At(1f, -1f), 1, PropRule.Careful),
            "the line slipped between the two walls where they meet at a corner");
    }

    [Test]
    public void ClearLineKeepsTheMarginButRampsToAGoalByAWall()
    {
        using var floor = new TestFloor();
        floor.Wall(0f, 0f, 0.5f, 0.5f);       // a pillar
        floor.Wall(-6.5f, 0f, 1f, 10f);       // a wall, its face at x = -6
        floor.Bake();
        PathGrid grid = floor.Grid;

        Vector3 from = floor.At(-4f, 0.875f), to = floor.At(4f, 0.875f);
        Assert.IsTrue(grid.HasLineOfSight(from, to, 1, PropRule.Careful), "the line past the pillar should be open");
        Assert.IsFalse(grid.HasClearLine(from, to, PropRule.Careful), "the line grazing the pillar's margin was taken");

        Vector2Int goal = floor.CellAt(-5.625f, -3.875f);
        Assert.AreEqual(1, grid.Clearance(goal, PropRule.Careful), "the goal should stand one cell off the wall");
        Assert.IsTrue(grid.HasClearLine(floor.At(-2f, -3.875f), floor.At(-5.625f, -3.875f), PropRule.Careful),
            "a goal by a wall can't be walked straight to");
    }

    [Test]
    public void ClearShapeRefusesABrushedTable()
    {
        using var floor = new TestFloor();
        floor.Bake();
        floor.Prop(0f, 2f, 1f, 1f, 30f).MarkNow(0f);
        floor.Prop(0f, -2f, 1f, 1f, 10f).MarkNow(0f);

        // 0.45 m off each prop's face: clear of the agent radius, inside agent radius + skin.
        Assert.IsFalse(floor.Grid.HasClearShape(floor.At(-3f, 1.05f), floor.At(3f, 1.05f), PropRule.Careful),
            "a line brushing a resting prop was taken");
        Assert.IsTrue(floor.Grid.HasClearShape(floor.At(-3f, -1.05f), floor.At(3f, -1.05f), PropRule.Forceful),
            "a hunter's line was refused by a light prop they'd shove");
    }

    [Test]
    public void PressedCrateThatWontMoveJams()
    {
        using var floor = new TestFloor();
        floor.Wall(1f, 0f, 1f, 4f);
        floor.Bake();
        GridObstacle crate = floor.Prop(0f, 0.125f, 1f, 1f, 10f);   // against the wall's face at x = 0.5
        crate.MarkNow(0f);
        Assert.IsTrue(crate.IsLight, "a 10 kg crate should start light");

        for (float t = 0f; t <= 0.6f; t += 0.02f) crate.NotePressed(t);
        Assert.IsFalse(crate.IsLight, "pressed for the jam window without moving, it should jam");
        crate.MarkNow(0.6f);
        Assert.IsTrue(crate.BlocksRoutes(PropRule.Forceful), "a jammed crate should block hunters' routes");
        Assert.IsFalse(floor.Grid.IsWalkable(floor.CellAt(0.125f, 0.125f), PropRule.Forceful), "a jammed crate should mark as heavy");

        crate.MarkNow(3.7f);
        Assert.IsTrue(crate.IsLight, "the jam should end after Jam Time");
        Assert.IsFalse(crate.BlocksRoutes(PropRule.Forceful), "a crate no longer jammed blocks hunters' routes");
    }

    // ---- spots inside areas, and the nearest reachable ground -------------------------------------------------------

    [Test]
    public void RandomSpotStaysInsideOnTheCentresSide()
    {
        using var floor = new TestFloor();
        floor.Wall(1.5f, 0f, 0.4f, 12f);
        floor.Bake();
        GridArea area = GridArea.Circle(floor.At(0f, 0f), 4f);
        Vector3 from = floor.At(0f, 0f);
        for (int i = 0; i < 100; i++)
        {
            Assert.IsTrue(floor.Grid.RandomSpotInArea(area, from, 1f, PropRule.Careful, out Vector3 spot), "no spot found");
            Assert.IsTrue(area.Contains(spot), $"{spot} is outside the area");
            Assert.Less(spot.x - TestFloor.Origin.x, 1.5f, $"{spot} is through the wall from the area's centre");
            Assert.GreaterOrEqual(VelocityUtil.FlatDistance(spot, from), 1f, $"{spot} is nearer than the minimum");
        }
    }

    [Test]
    public void RandomSpotFailsWhenNothingIsFarEnough()
    {
        using var floor = new TestFloor();
        floor.Bake();
        Assert.IsFalse(floor.Grid.RandomSpotInArea(GridArea.Circle(floor.At(0f, 0f), 1f), floor.At(0f, 0f), 5f, PropRule.Careful, out _));
    }

    [Test]
    public void NearestReachableFindsGroundOnTheWalkersSide()
    {
        using var floor = new TestFloor();
        // A 1 m square boxed in by walls, its middle at (4, 0).
        floor.Wall(4f, 0.7f, 1.8f, 0.4f);
        floor.Wall(4f, -0.7f, 1.8f, 0.4f);
        floor.Wall(3.3f, 0f, 0.4f, 1f);
        floor.Wall(4.7f, 0f, 0.4f, 1f);
        floor.Bake();
        Vector3 point = floor.At(4f, 0f);
        Assert.IsTrue(floor.Grid.NearestReachable(floor.At(-4f, 0f), point, 5f, PropRule.Careful, out Vector3 spot), "no ground found");
        Assert.IsTrue(floor.Grid.WorldToCell(spot, out Vector2Int cell) && floor.Grid.IsWalkable(cell, PropRule.Careful), "the spot isn't walkable");
        Vector3 local = spot - TestFloor.Origin;
        Assert.IsFalse(local.x > 3.1f && local.x < 4.9f && Mathf.Abs(local.z) < 0.9f, $"{spot} is inside the box");
        Assert.LessOrEqual(VelocityUtil.FlatDistance(spot, point), 5f);
        Assert.IsFalse(floor.Grid.NearestReachable(floor.At(-4f, 0f), point, 0.5f, PropRule.Careful, out _), "nothing reachable lies within 0.5 m");
    }
}
