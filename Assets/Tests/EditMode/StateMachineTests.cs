using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>The generic state machine: the table's priority, the order of a change, and the rules it enforces.</summary>
public class StateMachineTests
{
    private class Recorder : IState
    {
        private readonly List<string> _log;
        private readonly string _name;
        protected Recorder(List<string> log, string name) { _log = log; _name = name; }
        public void Enter() => _log.Add($"{_name}.Enter");
        public void Exit() => _log.Add($"{_name}.Exit");
        public void Tick() => _log.Add($"{_name}.Tick");
        public void FixedTick() { }
    }

    private sealed class A : Recorder { public A(List<string> log) : base(log, "A") { } }
    private sealed class B : Recorder { public B(List<string> log) : base(log, "B") { } }
    private sealed class C : Recorder { public C(List<string> log) : base(log, "C") { } }

    [Test]
    public void FirstTransitionThatHoldsWins()
    {
        var log = new List<string>();
        IState a = new A(log), b = new B(log), c = new C(log);
        var machine = new StateMachine();
        machine.At(a, b, () => true, "test");
        machine.At(a, c, () => true, "test");
        machine.SetState(a, "test");
        machine.Tick();
        Assert.AreSame(b, machine.Current);
    }

    [Test]
    public void AnyRowsComeFirst()
    {
        var log = new List<string>();
        IState a = new A(log), b = new B(log), c = new C(log);
        var machine = new StateMachine();
        machine.At(a, b, () => true, "test");
        machine.Any(c, () => true, "test");
        machine.SetState(a, "test");
        machine.Tick();
        Assert.AreSame(c, machine.Current);
    }

    [Test]
    public void AnyRowIntoTheCurrentStateDoesNotHoldBackItsOwnRows()
    {
        var log = new List<string>();
        IState a = new A(log), b = new B(log);
        var machine = new StateMachine();
        machine.Any(a, () => true, "test");
        machine.At(a, b, () => true, "test");
        machine.SetState(a, "test");
        machine.Tick();
        Assert.AreSame(b, machine.Current, "an any-state row into the state they are in should be skipped, not picked and dropped");
    }

    [Test]
    public void TickChangesThenTicksTheNewState()
    {
        var log = new List<string>();
        IState a = new A(log), b = new B(log);
        var machine = new StateMachine();
        machine.At(a, b, () => true, "test");
        machine.SetState(a, "test");
        log.Clear();
        machine.Tick();
        CollectionAssert.AreEqual(new[] { "A.Exit", "B.Enter", "B.Tick" }, log);
    }

    [Test]
    public void ChangeRunsExitChangedEnterInOrder()
    {
        var log = new List<string>();
        IState a = new A(log), b = new B(log);
        var machine = new StateMachine();
        machine.SetState(a, "test");
        machine.Changed += (from, to) => log.Add($"Changed({from.GetType().Name},{to.GetType().Name})");
        log.Clear();
        machine.SetState(b, "test");
        CollectionAssert.AreEqual(new[] { "A.Exit", "Changed(A,B)", "B.Enter" }, log);
    }

    [Test]
    public void SetStateToCurrentDoesNothing()
    {
        var log = new List<string>();
        IState a = new A(log);
        var machine = new StateMachine();
        machine.SetState(a, "test");
        log.Clear();
        machine.SetState(a, "test");
        CollectionAssert.IsEmpty(log);
    }

    [Test]
    public void TwoInstancesOfAStateTypeThrow()
    {
        var log = new List<string>();
        var machine = new StateMachine();
        machine.SetState(new A(log), "test");
        Assert.Throws<ArgumentException>(() => machine.SetState(new A(log), "test"));
    }

    [Test]
    public void SetStateInsideChangedThrows()
    {
        var log = new List<string>();
        IState a = new A(log), b = new B(log), c = new C(log);
        var machine = new StateMachine();
        machine.SetState(a, "test");
        machine.Changed += (_, _) => machine.SetState(c, "test");
        Assert.Throws<InvalidOperationException>(() => machine.SetState(b, "test"));
    }

    [Test]
    public void ReasonIsSetBeforeChanged()
    {
        var log = new List<string>();
        var machine = new StateMachine();
        var a = new A(log);
        var b = new B(log);
        machine.At(a, b, () => true, "because");
        machine.SetState(a, "start");
        string seen = null;
        machine.Changed += (_, _) => seen = machine.Reason;
        machine.Tick();
        Assert.AreEqual("because", seen, "a row's change should carry the row's reason");
        machine.SetState(a, "told");
        Assert.AreEqual("told", seen, "SetState should carry its caller's reason");
    }
}
