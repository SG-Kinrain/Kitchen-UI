using Fuju;
using Fuju.Animation;

namespace Kitchen.Core;

/// <summary>
/// The motion vocabulary of the whole application. Nothing here is linear: every movement eases in, eases out or
/// both, and things that follow the pointer or arrive under their own momentum use a spring.
/// </summary>
/// <remarks>
/// The curves are the ones motion design actually uses: a strong ease-out for things arriving, a quick ease-in for
/// things leaving (so they do not linger), and a symmetric ease-in-out for anything travelling between two places.
/// Durations stay in the 120-420 ms band; longer reads as sluggish, shorter reads as a cut.
/// </remarks>
public static class MotionKit
{
    /// <summary>Arrives quickly and settles: the default entrance.</summary>
    public static Easing Enter => Easing.CubicBezier(0.05f, 0.7f, 0.1f, 1f);

    /// <summary>Leaves without lingering.</summary>
    public static Easing Exit => Easing.CubicBezier(0.3f, 0f, 1f, 0.6f);

    /// <summary>Symmetric: something travelling from one place to another.</summary>
    public static Easing Travel => Easing.CubicBezier(0.65f, 0f, 0.35f, 1f);

    /// <summary>A short, understated move: hover, selection, a chip flipping.</summary>
    public static Motion Quick => Motion.Milliseconds(140, Enter);

    /// <summary>The default: panels, cards, screen switches.</summary>
    public static Motion Base => Motion.Milliseconds(240, Enter);

    /// <summary>Something large moving, or a deliberate pause before it settles.</summary>
    public static Motion Slow => Motion.Milliseconds(380, Travel);

    /// <summary>An exit.</summary>
    public static Motion Leave => Motion.Milliseconds(180, Exit);

    /// <summary>Arrives with weight and a little overshoot: the pet waking up, a card landing.</summary>
    public static Spring Pop => new(360f, 0.62f);

    /// <summary>Soft, no overshoot: breathing, a ring settling.</summary>
    public static Spring Settle => new(180f, 0.9f);

    /// <summary>Stagger between siblings: enough to read as a sequence, short enough to feel one move.</summary>
    public static readonly TimeSpan Stagger = TimeSpan.FromMilliseconds(46);
}
