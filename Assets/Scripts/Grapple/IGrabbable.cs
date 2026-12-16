/// <summary>
/// Something the chain can hold that wants to know: an enemy, who must stop steering while held and go loose when let go.
/// The tether moves the body as it moves any host; this only tells its owner when that starts and ends.
/// </summary>
public interface IGrabbable
{
    /// <summary>The chain has taken hold: stop steering, the rope owns the body now.</summary>
    void Grabbed();

    /// <summary>
    /// The chain let go: thrown, flung from a spin, or dropped. The tether has already given the body its velocity, so one
    /// report covers all three; `thrown` is true for a throw or a spin's aimed release, which anyone watching reads as a
    /// throw, and false for a plain drop.
    /// </summary>
    void Released(bool thrown);
}
