/// <summary>
/// Reads the pull button as a tap, a hold or a double tap. A press cracks the whip at once, so it answers, but what it
/// means is known only later: released inside the tap window it's a tap, held past it a hold. A tap yanks once the
/// double-tap window has passed since its release (a second press inside that window makes it a double tap instead),
/// and never before its crack lands. A hold reels, and letting go of it stops the host where it is. Any other press
/// while one is still playing out is ignored.
///
/// It reads times it is given, so it holds no clock and the tests can drive it. Its one-shot outputs hold for the
/// update that set them and clear on the next.
/// </summary>
public sealed class PullReading
{
    public enum Reading { None, Deciding, Tapped, Yank, Reel, SpinHere }

    private readonly float _tapWindow;
    private readonly float _doubleTapWindow;
    private bool _wasHeld;
    private float _pressedAt;
    private float _releasedAt;

    public Reading Current { get; private set; }
    /// <summary>The hand is on the chain: only for a press this reading took.</summary>
    public bool Gripped => Current is Reading.Deciding or Reading.Reel or Reading.SpinHere;
    /// <summary>A press was taken: crack the whip now.</summary>
    public bool CrackNow { get; private set; }
    /// <summary>A tap's yank lands now.</summary>
    public bool YankNow { get; private set; }
    /// <summary>A hold was let go: stop the host's approach now.</summary>
    public bool StopReelNow { get; private set; }
    /// <summary>A double tap: spin the host where it is now.</summary>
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
        ClearOneShots();
        _wasHeld = held;
        if (held) Press(now);
    }

    /// <summary>One frame: `held` is the button now, `crackEnds` when the last crack lands.</summary>
    public void Update(bool held, float now, float crackEnds)
    {
        ClearOneShots();
        bool pressed = held && !_wasHeld;
        _wasHeld = held;

        // A tap whose window passed between frames is a yank before anything else is read, so a late second press
        // can't make it a double tap.
        if (Current == Reading.Tapped && now - _releasedAt > _doubleTapWindow) Current = Reading.Yank;

        if (pressed)
        {
            if (Current == Reading.Tapped)
            {
                Current = Reading.SpinHere;
                SpinNow = true;
            }
            else if (Current == Reading.None) Press(now);
        }

        switch (Current)
        {
            case Reading.Deciding when !held:
                Current = Reading.Tapped;
                _releasedAt = now;
                break;
            case Reading.Deciding when now - _pressedAt >= _tapWindow:
                Current = Reading.Reel;
                break;
            case Reading.SpinHere when !held:
                Current = Reading.None;
                break;
            // Let go before a long rope's crack landed, nothing was reeled yet: it was a tap.
            case Reading.Reel when !held && now < crackEnds:
                Current = Reading.Yank;
                break;
            case Reading.Reel when !held:
                Current = Reading.None;
                StopReelNow = true;
                break;
        }

        if (Current == Reading.Yank && now >= crackEnds)
        {
            Current = Reading.None;
            YankNow = true;
        }
    }

    private void Press(float now)
    {
        Current = Reading.Deciding;
        _pressedAt = now;
        CrackNow = true;
    }

    private void ClearOneShots() => CrackNow = YankNow = StopReelNow = SpinNow = false;
}
