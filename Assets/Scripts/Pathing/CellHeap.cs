/// <summary>
/// A binary min-heap of (cell, cost) integers: the open set of a grid search. It never decreases a key: a cheaper route
/// to a queued cell pushes it again, and the search skips the stale entry when it pops.
/// </summary>
public class CellHeap
{
    private int[] _cells = new int[256];
    private int[] _costs = new int[256];
    private int _count;

    public void Clear() => _count = 0;

    public void Push(int cell, int cost)
    {
        if (_count == _cells.Length)
        {
            System.Array.Resize(ref _cells, _count * 2);
            System.Array.Resize(ref _costs, _count * 2);
        }
        int i = _count++;
        while (i > 0)
        {
            int parent = (i - 1) / 2;
            if (_costs[parent] <= cost) break;
            _cells[i] = _cells[parent];
            _costs[i] = _costs[parent];
            i = parent;
        }
        _cells[i] = cell;
        _costs[i] = cost;
    }

    public bool TryPop(out int cell, out int cost)
    {
        if (_count == 0)
        {
            cell = cost = 0;
            return false;
        }
        cell = _cells[0];
        cost = _costs[0];
        _count--;
        int lastCell = _cells[_count], lastCost = _costs[_count];
        int i = 0;
        while (true)
        {
            int child = 2 * i + 1;
            if (child >= _count) break;
            if (child + 1 < _count && _costs[child + 1] < _costs[child]) child++;
            if (_costs[child] >= lastCost) break;
            _cells[i] = _cells[child];
            _costs[i] = _costs[child];
            i = child;
        }
        _cells[i] = lastCell;
        _costs[i] = lastCost;
        return true;
    }
}
