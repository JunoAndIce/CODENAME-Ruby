using NUnit.Framework;

// A glass wall is a pane 0.1 m thick, less than half a cell: the bake must still treat it as a wall wherever it falls
// between cell centres, or routes and straight lines walk through it.
public class GlassPaneTests
{
    private const float PaneThickness = 0.1f;

    [TestCase(0f)]
    [TestCase(0.06f)]
    [TestCase(0.125f)]
    [TestCase(0.19f)]
    public void APaneBlocksRoutesAcrossItWhereverItFalls(float offset)
    {
        using var floor = new TestFloor(size: 20f);
        floor.Wall(offset, 0f, PaneThickness, 8f);
        floor.Bake();

        Assert.IsFalse(floor.IsWalkableAt(offset, 0f), "the pane's own cell is walkable");
        Assert.IsFalse(floor.Grid.HasClearLine(floor.At(-3f, 0f), floor.At(3f, 0f), PropRule.Careful), "a straight line runs through the pane");
        Assert.IsFalse(floor.Grid.HasClearShape(floor.At(-3f, 0f), floor.At(3f, 0f), PropRule.Careful), "a body's shape fits through the pane");
    }
}
