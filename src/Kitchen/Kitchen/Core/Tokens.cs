using Fuju;

namespace Kitchen.Core;

/// <summary>
/// The palette and the measures every view shares. Colours are deliberately few: a warm paper surface for the
/// kitchen, one accent for "fire", one for each traffic light, and a neutral ink ramp.
/// </summary>
public static class Tokens
{
    // ---- Surfaces ----
    public static readonly Color Scrim = Color.Argb(0xB8100E10);          // the curtain behind the kitchen
    public static readonly Color Veil = Color.Argb(0x8C141216);           // the curtain's own wash, over the blurred desktop
    public static readonly Color Panel = Color.Argb(0xF01A181B);          // a panel on the countertop
    public static readonly Color PanelRaised = Color.Argb(0xF5242124);    // a card lifted above the panel
    public static readonly Color Stroke = Color.Argb(0x2EFFFFFF);         // hairlines
    public static readonly Color StrokeStrong = Color.Argb(0x55FFFFFF);

    // ---- Ink ----
    public static readonly Color Ink = Color.Argb(0xFFF6F3EE);
    public static readonly Color InkMuted = Color.Argb(0xA8F6F3EE);
    public static readonly Color InkFaint = Color.Argb(0x5CF6F3EE);

    // ---- Accents ----
    public static readonly Color Fire = Color.Argb(0xFFFF7A45);           // 开火
    public static readonly Color FireSoft = Color.Argb(0x33FF7A45);
    public static readonly Color Green = Color.Argb(0xFF62C98B);
    public static readonly Color Yellow = Color.Argb(0xFFF2C14E);
    public static readonly Color Red = Color.Argb(0xFFE5695F);
    public static readonly Color Blue = Color.Argb(0xFF63A9F0);
    public static readonly Color Violet = Color.Argb(0xFFA88BE8);

    // ---- Pet ----
    public static readonly Color PetBody = Color.Argb(0xFFFFD9A8);
    public static readonly Color PetShadow = Color.Argb(0x40000000);

    // ---- Measures ----
    public const float RadiusPanel = 18f;
    public const float RadiusCard = 12f;
    public const float RadiusChip = 999f;
    public const float RailWidth = 132f;
    public const float TopBarHeight = 116f;
    public const float TrayHeight = 148f;
    public const float CardWidth = 156f;
    public const float CardHeight = 96f;
    public const float PetSize = 112f;
}
