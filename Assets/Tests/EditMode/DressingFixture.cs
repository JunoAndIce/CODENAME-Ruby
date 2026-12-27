using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>A level with a small catalog of damage, and a dressing whose arrangements each test writes for itself.</summary>
public abstract class DressingFixture : LevelFixture
{
    private const string StandIns = "Assets/Prefabs/StandIns/";

    protected LevelDressing Dressing;

    [SetUp]
    public void SetUpDressing()
    {
        Entry("worktable", "Folding Table", StandIns + "Folding Table.prefab", top: 0.75f);
        Entry("mug", "Mug", StandIns + "Mug.prefab", small: true);
        Entry("rubble_l", "Rubble Heap", StandIns + "Rubble Heap.prefab");
        Entry("rubble_s", "Rubble, Low", StandIns + "Rubble, Low.prefab");
        Entry("debris", "Debris", StandIns + "Debris.prefab");
        Entry("barricade", "Barricade", StandIns + "Barricade.prefab");
        Entry("bin", "Bin", StandIns + "Bin.prefab");
        Entry("bedroll", "Bedroll", StandIns + "Bedroll.prefab");
        Entry("cables", "Cables", StandIns + "Cables.prefab");
        Entry("ceilinglight", "Ceiling Light", StandIns + "Ceiling Light.prefab");
        Entry("counter", "Front Counter", "Assets/Prefabs/Level/Front Counter.prefab", top: 1.1f);
        Dressing = Make(ScriptableObject.CreateInstance<LevelDressing>());
        Dressing.Kinds.Add(new RoomKind { Name = "plain", LiesAbout = { Set("Bin", ("bin", 0f, 0f)) } });
    }

    protected LevelPiece Set(string name, params (string id, float x, float z)[] items)
    {
        LevelPiece piece = Make(ScriptableObject.CreateInstance<LevelPiece>());
        piece.name = name;
        foreach ((string id, float x, float z) in items)
            piece.Content.Items.Add(new LevelItem { Id = piece.Content.Items.Count + 1, CatalogId = id, Position = new Vector2(x, z) });
        return piece;
    }

    protected static DressingPart Part(Spot where, int many, params LevelPiece[] anyOf) =>
        new() { AnyOf = anyOf.ToList(), Where = where, AtLeast = many, AtMost = many };

    protected Arrangement Arrange(string name, params DressingPart[] parts)
    {
        var arrangement = new Arrangement { Name = name, State = RoomState.Wrecked, Parts = parts.ToList() };
        Dressing.Arrangements.Add(arrangement);
        return arrangement;
    }

    protected void Door(bool alongX, int at, int from, int to) =>
        Assert.IsTrue(LevelEdits.AddOpening(Plan, alongX, Far + at, Far + from, Far + to, OpeningKind.Doorway, out _, out string why), why);
}
