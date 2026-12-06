using Fuju;

namespace Kitchen.Core;

/// <summary>
/// The palette and measures every view shares. Surfaces are layered in four clear depths over the blurred desktop:
/// <see cref="Veil"/> (full-screen wash) → <see cref="Surface1"/> (chrome panels: top bar, rail, tray) →
/// <see cref="Surface2"/> (cards &amp; interactive chips) → <see cref="Surface3"/> (hover/raised badges &amp; popovers).
/// </summary>
public static class Tokens
{
    // ---- Layered Surfaces (4 clear elevation tiers over Acrylic blur) ----
    public static readonly Color Scrim = Color.Argb(0xC80E0D10);          // opaque fallback scrim
    public static readonly Color Veil = Color.Argb(0x8A100F13);           // full-screen translucent veil over system acrylic
    public static readonly Color Panel = Color.Argb(0xCC18171C);          // tier 1: rail / tray / flow container
    public static readonly Color PanelRaised = Color.Argb(0xE6232128);    // tier 2: cards / chips
    public static readonly Color PanelHover = Color.Argb(0xF22D2A33);     // tier 3: hovered/active surfaces
    public static readonly Color PanelPressed = Color.Argb(0xF51E1C22);   // pressed surface

    // ---- Hairlines & Focus ----
    public static readonly Color StrokeSubtle = Color.Argb(0x1CFFFFFF);   // quiet divider
    public static readonly Color Stroke = Color.Argb(0x2EFFFFFF);         // default card/panel edge
    public static readonly Color StrokeStrong = Color.Argb(0x5AFFFFFF);   // hover/selected edge
    public static readonly Color FocusRing = Color.Argb(0xCCFF8E5E);      // keyboard focus ring

    // ---- Ink Ramp ----
    public static readonly Color Ink = Color.Argb(0xFFF6F3EE);            // primary text
    public static readonly Color InkMuted = Color.Argb(0xB8F6F3EE);       // secondary labels
    public static readonly Color InkFaint = Color.Argb(0x70F6F3EE);       // metadata / hints

    // ---- Semantic Accents ----
    public static readonly Color Fire = Color.Argb(0xFFFF7A45);           // write / fire
    public static readonly Color FireHover = Color.Argb(0xFFFF8D5E);
    public static readonly Color FirePressed = Color.Argb(0xFFE66534);
    public static readonly Color FireSoft = Color.Argb(0x36FF7A45);
    public static readonly Color Green = Color.Argb(0xFF5AD08C);          // proceeding / active window
    public static readonly Color Yellow = Color.Argb(0xFFF3C350);         // yellow light 3s buffer
    public static readonly Color YellowSoft = Color.Argb(0x2EF3C350);
    public static readonly Color Red = Color.Argb(0xFFEC6A61);            // delete / red light
    public static readonly Color RedSoft = Color.Argb(0x2EEC6A61);
    public static readonly Color Blue = Color.Argb(0xFF66AEF6);           // read-only / reference
    public static readonly Color BlueSoft = Color.Argb(0x2E66AEF6);
    public static readonly Color Violet = Color.Argb(0xFFAE90EC);         // fork / step
    public static readonly Color VioletSoft = Color.Argb(0x2EAE90EC);

    // ---- Pet ----
    public static readonly Color PetBody = Color.Argb(0xFFFFD8A8);
    public static readonly Color PetBlush = Color.Argb(0x55FF8468);
    public static readonly Color PetShadow = Color.Argb(0x40000000);

    // ---- Measures ----
    public const float RadiusPanel = 18f;
    public const float RadiusCard = 13f;
    public const float RadiusChip = 999f;
    public const float RailWidth = 156f;
    public const float TopBarHeight = 90f;
    public const float TrayHeight = 196f;
    public const float PetSize = 112f;
}
