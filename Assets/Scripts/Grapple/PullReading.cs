/// <summary>
/// Reads the pull button as a tap, a hold or a double tap. A press cracks the whip at once, so it answers, but nothing
/// moves until the pull window, counted from that press, says what it meant: pressed again inside it, it's a double tap
/// and swings the host at once; let go when it ends, it's a tap and yanks; still held, it reels. Letting go of a reel
/// stops the host where it is.
///
/// The yank waits so that a double tap never pulls. Sent off as the first tap was let go, it had the host moving before
/// the second press could say it was meant to swing. A press soon after a swing is another swing.
///
/// It reads times it is given, so it holds no clock and the tests can drive it. Its one-shot outputs hold for the
/// update that set them and clear on the next.
/// </summary>
public sealed class PullReading
{
    public enum Reading { None, Deciding, Reel, SpinHere }

    private readonly float _window;
    private bool _wasHeld;
    private float _pressedAt;
    private float _swingsUntil = float.NegativeInfinity;   // a press up to then follows a swing, and swings again

    public Reading Current { get; private set; }
    /// <summary>The hand is on the chain. Not while a press is still being read: gripped, the rope drags the host after
    /// her as she walks, which is a pull.</summary>
    public bool Gripped => Current is Reading.Reel or Reading.SpinHere;
    /// <summary>A first press: crack the whip now.</summary>
    public bool CrackNow { get; private set; }
    /// <summary>A tap's yank lands now.</summary>
    public bool YankNow { get; private set; }
    /// <summary>A hold was let go: stop the host's approach now.</summary>
    public bool StopReelNow { get; private set; }
    /// <summary>A double tap: swing the host where it is now.</summary>
    public bool SpinNow { get; private set; }

    public PullReading(float window) => _window = window;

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

    /// <summary>One frame: `held` is the button now, `pressed` whether it went down during the frame, which `held` alone
    /// misses when it is up again, or was up only within the frame.</summary>
    public void Update(bool held, float now, bool pressed = false)
    {
        ClearOneShots();
        if (pressed && _wasHeld) Release(now);
        // Before the window is closed, so a second press on the very frame it ends still swings.
        if (pressed || (held && !_wasHeld)) Press(now);
        if (!held) Release(now);
        _wasHeld = held;

        if (Current != Reading.Deciding || now - _pressedAt < _window) return;
        Current = held ? Reading.Reel : Reading.None;
        YankNow = !held;
    }

    private void Press(float now)
    {
        // Still deciding, the first press was let go and not yet played out: this is the second.
        if (Current == Reading.Deciding || now <= _swingsUntil)
        {
            Current = Reading.SpinHere;
            SpinNow = true;
            return;
        }
        Current = Reading.Deciding;
        _pressedAt = now;
        CrackNow = true;
    }

    // Letting go while it's still deciding changes nothing: the window's end reads whether the button is down.
    private void Release(float now)
    {
        if (Current == Reading.Reel)
        {
            Current = Reading.None;
            StopReelNow = true;
        }
        else if (Current == Reading.SpinHere)
        {
            Current = Reading.None;
            _swingsUntil = now + _window;
        }
    }

    private void ClearOneShots() => CrackNow = YankNow = StopReelNow = SpinNow = false;
}
