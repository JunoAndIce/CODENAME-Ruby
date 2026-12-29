using System;
using System.Collections.Generic;
using System.Linq;
using Object = UnityEngine.Object;

/// <summary>
/// The scene's baked grid answering as it does in play, until disposed. Edit mode leaves a grid out of PathGrid.All, so
/// nothing finds it, and its bake leaves props out, so a shout would carry through a doorway a crate stands in. Inside the
/// scope the grid is listed and resting props are marked; afterwards both are undone, because the problems list judges the
/// level on the bare bake.
/// </summary>
internal sealed class PlayGrid : IDisposable
{
    private readonly PathGrid _grid;
    private readonly bool _listed;
    private readonly List<GridObstacle> _marked = new();

    public PlayGrid(PathGrid grid)
    {
        if (!grid.IsBaked) throw new InvalidOperationException($"{grid.name} hasn't been baked, so it can't answer as in play.");
        _grid = grid;
        _listed = !PathGrid.All.Contains(grid);
        if (_listed) PathGrid.All.Add(grid);
        // One off the floor is on no grid in play either, and marking it would log play's warning on every pass.
        foreach (GridObstacle prop in Object.FindObjectsByType<GridObstacle>().Where(prop => prop.isActiveAndEnabled && !prop.IsMarked && grid.Covers(prop.transform.position)))
        {
            prop.MarkAtRest();
            _marked.Add(prop);
        }
    }

    public void Dispose()
    {
        foreach (GridObstacle prop in _marked) if (prop != null) prop.Unmark();
        if (_listed) PathGrid.All.Remove(_grid);
    }
}
