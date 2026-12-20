/// <summary>
/// Reads the pull button as a tap, a hold or a double tap. A press cracks the whip at once, so it answers, but what it
/// means is known only later: released inside the tap window it's a tap, held past it a hold. A tap yanks as soon as it is
/// let go, and never before its crack lands. A hold reels, and letting go of it stops the host where it is.
///
/// A second press soon after a tap swings the host, and so does each one soon after a swing. No press is ever ignored: the
/// yank used to wait to see whether a second press came, and one that came as it went off did nothing.
///
/// It reads times it is given, so it holds no clock and the tests can drive it. Its one-shot outputs hold for the
/// update that set them and clear on the next.
/// </summary>
public sealed class PullReading
{
    public enum Reading { None, Deciding, Yank, Reel, SpinHere }

    private readonly float _tapWindow;
    private readonly float _doubleTapWindow;
    private bool _wasHeld;
    private float _pressedAt;
    private float _swingsUntil = float.NegativeInfinity;   // a press up to then is the second half of a double tap

    public Reading Current { get; private set; }
    /// <summary>The hand is on the chain.</summary>
    public bool Gripped => Current is Reading.Deciding or Reading.Reel or Reading.SpinHere;
    /// <summary>A first press: crack the whip now.</summary>
    public bool CrackNow { get; private set; }
    /// <summary>A tap's yank lands now.</summary>
    public bool YankNow { get; private set; }
    /// <summary>A hold was let go: stop the host's approach now.</summary>
    public bool StopReelNow { get; private set; }
    /// <summary>A double tap: swing the host where it is now.</summary>
    public bool SpinNow { get; private set; }

    public PullReading(float tapWindow, float doubleTapWindow)
    {
        _tapWindow = tapWindow;
        _doubleTapWindow = doubleTapWindow;
    }

    /// <summary>Starts afresh when the whip lands. A press held through the flight counts as a press now, as a held
    /// right click buffers its charge.</summary>
    public void Begin(bool held, float now)
    {
        Current = Reading.None;
        _swingsUntil = float.NegativeInfinity;
        ClearOneShots();
        _wasHeld = held;
        if (held) Press(now);
    }

    /// <summary>One frame: `held` is the button now, `crackEnds` when the last crack lands, `pressed` whether it went down
    /// during the frame, which `held` alone misses when it is up again, or was up only within the frame.</summary>
    public void Update(bool held, float now, float crackEnds, bool pressed = false)
    {
        ClearOneShots();
        if (pressed && _wasHeld) Release(now, crackEnds);
        if (pressed || (held && !_wasHeld)) Press(now);
        if (!held) Release(now, crackEnds);
        _wasHeld = held;

        if (Current == Reading.Deciding && now - _pressedAt >= _tapWindow) Current = Reading.Reel;
        if (Current == Reading.Yank && now >= crackEnds)
        {
            Current = Reading.None;
            YankNow = true;
        }
    }

    private void Press(float now)
    {
        // A yank still waiting on its crack is the first tap not yet played out, however long ago it was let go. It lands
        // with the swing instead of being dropped: a rope caught on a corner can't swing yet, and the yank hauls it there.
        bool yankDue = Current == Reading.Yank;
        if (yankDue || now <= _swingsUntil)
        {
            Current = Reading.SpinHere;
            SpinNow = true;
            YankNow = yankDue;
            return;
        }
        Current = Reading.Deciding;
        _pressedAt = now;
        CrackNow = true;
    }

    private void Release(float now, float crackEnds)
    {
        switch (Current)
        {
            case Reading.Deciding:
                Current = Reading.Yank;
                break;
            // Let go before a long rope's crack landed, nothing was reeled yet: it was a tap.
            case Reading.Reel when now < crackEnds:
                Current = Reading.Yank;
                break;
            case Reading.Reel:
                Current = Reading.None;
                StopReelNow = true;
                break;
            case Reading.SpinHere:
                Current = Reading.None;
                _swingsUntil = now + _doubleTapWindow;
                return;
            default:
                return;
        }
        // Reckoned from the press as well, so a tap held a little long still starts a double tap, while a reel let go and
        // taken up again reels on.
        _swingsUntil = System.Math.Min(now, _pressedAt + _tapWindow) + _doubleTapWindow;
    }

    private void ClearOneShots() => CrackNow = YankNow = StopReelNow = SpinNow = false;
}
