using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The squad's shared picture of Ruby, owned and ticked by Intel. Bodies and loose guns are no part of it: each enemy
/// keeps their own (EnemyMemory), so only one who found a thing goes to it.
/// Reports wait in an inbox; every interval the inbox is merged into a new immutable IntelSnapshot
/// (Published) that every enemy reads. It is stale on purpose: between publishes it lags the truth,
/// so a fight Ruby has left doesn't end the instant she is out of sight, and an enemy mid-decision
/// holds a snapshot that can't change under them.
/// </summary>
public class KnowledgePool
{
    private RubyFact _pendingRuby;
    private bool _hasPendingRuby;
    private EnemyController _pendingReporter;
    private float _nextPublish;

    /// <summary>The pool as of the last publish. A new object each time, so one in hand never changes.</summary>
    public IntelSnapshot Published { get; private set; } = IntelSnapshot.Empty;

    /// <summary>Drops a sighting in the inbox. It reaches everyone at the next publish; the newest report wins.</summary>
    public void Report(RubyFact fact, EnemyController reporter)
    {
        if (_hasPendingRuby && _pendingRuby.Time >= fact.Time && !fact.AddsBehindTo(_pendingRuby)) return;
        _pendingRuby = fact;
        _hasPendingRuby = true;
        _pendingReporter = reporter;
    }

    /// <summary>
    /// Publishes the inbox when the interval has passed. The publish logs against logContext, the
    /// Intel: a plain class has no Unity Object of its own to click through to.
    /// </summary>
    public void Tick(float interval, Object logContext)
    {
        if (Time.time < _nextPublish) return;
        _nextPublish = Time.time + interval;
        Publish(logContext);
    }

    private void Publish(Object logContext)
    {
        bool rubyChanged = _hasPendingRuby && (!Published.RedReported || _pendingRuby.Time > Published.Red.Time || _pendingRuby.AddsBehindTo(Published.Red));
        if (!rubyChanged) return;

        // Always a new object: an enemy mid-decision holds the old one and must see it unchanged.
        Published = new IntelSnapshot(true, _pendingRuby);

        DebugLog.Info($"Intel published: Ruby last at {Published.Red.Position} (reported by {(_pendingReporter != null ? _pendingReporter.name : "someone")}).", logContext);
    }
}
