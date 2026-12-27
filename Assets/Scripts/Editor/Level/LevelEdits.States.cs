using System.Collections.Generic;
using System.Linq;

/// <summary>Editing what state rooms are in: the edits that dress them. Each replaces only what an earlier one laid.</summary>
public static partial class LevelEdits
{
    /// <summary>Lays a state's damage in rooms, in place of what an earlier state laid. Intact lays none.</summary>
    public static void SetState(LevelPlan p, IReadOnlyList<LevelRoom> rooms, RoomState state, LevelCatalog catalog, LevelDressing dressing) =>
        Change(p, "Set room state", LevelGroups.Items, () =>
        {
            foreach (LevelRoom room in rooms)
            {
                // Its dice say which of the old state's arrangements it had, and mean nothing among the new one's.
                if (room.State != state) room.Damage.Seed = 0;
                room.State = state;
            }
            foreach (LevelRoom room in rooms) Dress(p, room, catalog, dressing, false);
        });

    /// <summary>Brings what the Wolves use a room for into it, or takes it out again. The damage stays as it is.</summary>
    public static void SetWolves(LevelPlan p, IReadOnlyList<LevelRoom> rooms, bool wolves, LevelCatalog catalog, LevelDressing dressing) =>
        Change(p, "Set rooms used by the Wolves", LevelGroups.Items, () =>
        {
            foreach (LevelRoom room in rooms)
            {
                if (room.Wolves != wolves) room.WolvesThings.Seed = 0;
                room.Wolves = wolves;
            }
            foreach (LevelRoom room in rooms) Dress(p, room, catalog, dressing, true);
        });

    /// <summary>Dresses rooms again as they are set, another way.</summary>
    public static void Reroll(LevelPlan p, IReadOnlyList<LevelRoom> rooms, LevelCatalog catalog, LevelDressing dressing) =>
        Change(p, "Reroll room", LevelGroups.Items, () =>
        {
            foreach (LevelRoom room in rooms)
            {
                Undress(p, room, catalog, false);
                // Rubble fills what floor there is, so what they brought is laid before it.
                Dress(p, room, catalog, dressing, true);
                Dress(p, room, catalog, dressing, false);
            }
        });

    /// <summary>Says what rooms are used for. It decides what lies about in them the next time they are dressed.</summary>
    public static void SetKind(LevelPlan p, IReadOnlyList<LevelRoom> rooms, string kind) => Change(p, "Set room kind", LevelGroups.Items, () =>
    {
        foreach (LevelRoom room in rooms) room.Kind = kind;
    });

    private static void Dress(LevelPlan p, LevelRoom room, LevelCatalog catalog, LevelDressing dressing, bool wolves)
    {
        Undress(p, room, catalog, wolves);
        if (!LevelDresser.IsDressed(room, wolves)) return;
        RoomDressing half = room.Half(wolves);
        half.Seed = LevelDresser.NextSeed(p, room, dressing, wolves);
        Dressed made = LevelDresser.Dress(p, room, catalog, dressing, wolves);
        half.LeftOut.AddRange(made.LeftOut);
        half.Faults.AddRange(made.Faults);

        Dictionary<int, int> ids = made.Items.ToDictionary(item => item.Id, _ => p.NextId());
        foreach (LevelItem item in made.Items)
        {
            item.Id = ids[item.Id];
            if (item.On != -1) item.On = ids[item.On];
        }
        p.Items.AddRange(made.Items);
    }

    private static void Undress(LevelPlan p, LevelRoom room, LevelCatalog catalog, bool wolves)
    {
        RoomDressing half = room.Half(wolves);
        half.LeftOut.Clear();
        half.Faults.Clear();
        var gone = new HashSet<int>(DressingOf(p, room).Where(item => item.ForWolves == wolves).Select(item => item.Id));
        p.Items.RemoveAll(item => gone.Contains(item.Id));
        foreach (LevelItem item in p.Items)
            if (gone.Contains(item.On)) Refoot(p, catalog, item);
    }
}
