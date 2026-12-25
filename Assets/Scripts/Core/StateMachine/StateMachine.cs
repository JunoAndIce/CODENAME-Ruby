using System;
using System.Collections.Generic;

/// <summary>
/// Generic state machine, run by the enemy. States are keyed by type, so each state class has one instance per
/// machine, built once and reused across every change. The owner builds the whole table in one place; states never
/// name other states, they expose what the table's conditions read.
///
/// The table's order is its priority: each Tick tries the any-state rows first, then the current state's, in the order
/// they were added, and the first whose condition holds wins. Things done to the owner from outside, which can't be
/// polled for, go through SetState. Every change carries a reason, so each one can be traced to the one decision that
/// made it.
/// </summary>
public class StateMachine
{
    private readonly struct Row
    {
        public readonly IState To;
        public readonly Func<bool> When;
        public readonly string Why;
        public Row(IState to, Func<bool> when, string why) { To = to; When = when; Why = why; }
    }

    private readonly Dictionary<Type, IState> _states = new();
    private readonly Dictionary<IState, List<Row>> _rows = new();
    private readonly List<Row> _anyRows = new();
    private bool _changing;

    public IState Current { get; private set; }

    /// <summary>
    /// Why the last change happened: the row's reason, or SetState's caller's. Set before Changed is raised, so a
    /// handler can say why.
    /// </summary>
    public string Reason { get; private set; }

    /// <summary>
    /// Raised on every change, by the table or by SetState, with (from, to), after the old state's Exit and before the
    /// new one's Enter; from is null on the first. For state the owner keeps across several states, which no one Exit
    /// can clear because it doesn't know where it goes. A handler (or an Exit) that changes state throws: its change
    /// would run between this change's Exit and Enter, entering the new state from one already left.
    /// </summary>
    public event Action<IState, IState> Changed;

    /// <summary>A row from one state to another, taken when `when` holds; `why` says so in the change's report.</summary>
    public void At(IState from, IState to, Func<bool> when, string why) => RowsOf(Register(from)).Add(new Row(Register(to), when, why));

    /// <summary>A row from any state, tried before the current state's own. Skipped while already in its target, so
    /// it can't hold the current state's own rows back.</summary>
    public void Any(IState to, Func<bool> when, string why) => _anyRows.Add(new Row(Register(to), when, why));

    /// <summary>Changes state now, for things done from outside that no row can poll for; `why` says what happened.
    /// Already in `state`, nothing happens.</summary>
    public void SetState(IState state, string why)
    {
        if (_changing) throw new InvalidOperationException($"SetState({state.GetType().Name}, \"{why}\") during a change of state: an Exit or a Changed handler must not change state.");
        Register(state);
        if (Current == state) return;

        IState from = Current;
        _changing = true;
        try
        {
            from?.Exit();
            Current = state;
            Reason = why;
            Changed?.Invoke(from, state);
        }
        finally
        {
            _changing = false;
        }
        state.Enter();
    }

    /// <summary>Each frame: takes the first transition that holds, then ticks the state it leaves them in.</summary>
    public void Tick()
    {
        Row? next = Pick();
        if (next.HasValue) SetState(next.Value.To, next.Value.Why);
        Current?.Tick();
    }

    public void FixedTick() => Current?.FixedTick();

    private Row? Pick()
    {
        foreach (Row row in _anyRows)
            if (row.To != Current && row.When()) return row;
        if (Current == null || !_rows.TryGetValue(Current, out List<Row> rows)) return null;
        foreach (Row row in rows)
            if (row.When()) return row;
        return null;
    }

    // One instance per type: a second would split one state's rows and data between two objects.
    private IState Register(IState state)
    {
        Type type = state.GetType();
        if (_states.TryGetValue(type, out IState known))
        {
            if (known != state) throw new ArgumentException($"A second {type.Name} was given to a machine that already has one.", nameof(state));
            return state;
        }
        _states.Add(type, state);
        return state;
    }

    private List<Row> RowsOf(IState state)
    {
        if (!_rows.TryGetValue(state, out List<Row> rows))
        {
            rows = new List<Row>();
            _rows.Add(state, rows);
        }
        return rows;
    }
}
