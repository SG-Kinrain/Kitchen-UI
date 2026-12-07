using Fuju;
using Fuju.Theming;

namespace Kitchen.Core;

/// <summary>Supported visual themes for Kitchen-UI.</summary>
public enum KitchenThemeId
{
    /// <summary>Windows 11 Task View style: bright frosted Acrylic veil, clean white cards, crisp soft shadows.</summary>
    Win11Light,

    /// <summary>Windows 11 Dark Acrylic style: warm deep glass surfaces over a dark translucent veil.</summary>
    Win11Dark,

    /// <summary>Placeholder for a future macOS Liquid Glass theme.</summary>
    LiquidGlass,
}

/// <summary>Immutable colour &amp; material palette for one theme.</summary>
public sealed record KitchenPalette(
    KitchenThemeId Id,
    ThemeVariant Variant,
    uint BlurTintAbgr,
    Color Veil,
    Color Scrim,
    Color Panel,
    Color PanelRaised,
    Color PanelHover,
    Color PanelPressed,
    Color CanvasWell,
    Color GridDot,
    Color StrokeSubtle,
    Color Stroke,
    Color StrokeStrong,
    Color FocusRing,
    Color Ink,
    Color InkMuted,
    Color InkFaint,
    Color Accent,
    Color AccentHover,
    Color AccentPressed,
    Color AccentSoft,
    Color OnAccent,
    Color Fire,
    Color FireHover,
    Color FirePressed,
    Color FireSoft,
    Color Green,
    Color Yellow,
    Color YellowSoft,
    Color Red,
    Color RedSoft,
    Color Blue,
    Color BlueSoft,
    Color Violet,
    Color VioletSoft);

/// <summary>
/// Runtime theme registry powered by a reactive <see cref="Signal{T}"/>. Switching themes immediately updates
/// every view that reads <see cref="Tokens"/> inside a tracked lambda or <see cref="UI.Dynamic"/>.
/// </summary>
public static class ThemeManager
{
    private static readonly Signal<KitchenThemeId> ThemeSignal = new(DetectInitialTheme());

    /// <summary>All themes exposed in the switcher (including planned cross-platform placeholders).</summary>
    public static readonly KitchenThemeId[] AllThemes =
    [
        KitchenThemeId.Win11Light,
        KitchenThemeId.Win11Dark,
        KitchenThemeId.LiquidGlass,
    ];

    /// <summary>Current active theme id.</summary>
    public static KitchenThemeId CurrentId => ThemeSignal.Value;

    /// <summary>Current resolved palette.</summary>
    public static KitchenPalette Current => For(ThemeSignal.Value);

    /// <summary>Switches the active theme.</summary>
    public static void Use(KitchenThemeId id) => ThemeSignal.Value = id;

    /// <summary>Cycles through registered themes.</summary>
    public static void Cycle() => Use(CurrentId switch
    {
        KitchenThemeId.Win11Light => KitchenThemeId.Win11Dark,
        KitchenThemeId.Win11Dark => KitchenThemeId.LiquidGlass,
        _ => KitchenThemeId.Win11Light,
    });

    /// <summary>Returns the palette for a specific theme id.</summary>
    public static KitchenPalette For(KitchenThemeId id) => id switch
    {
        KitchenThemeId.Win11Dark => Win11DarkPalette,
        KitchenThemeId.LiquidGlass => LiquidGlassPlaceholderPalette,
        _ => Win11LightPalette,
    };

    private static KitchenThemeId DetectInitialTheme()
    {
        string? env = Environment.GetEnvironmentVariable("KITCHEN_UI_THEME");
        if (string.Equals(env, "dark", StringComparison.OrdinalIgnoreCase)
            || string.Equals(env, "win11-dark", StringComparison.OrdinalIgnoreCase))
            return KitchenThemeId.Win11Dark;
        if (string.Equals(env, "glass", StringComparison.OrdinalIgnoreCase)
            || string.Equals(env, "liquid-glass", StringComparison.OrdinalIgnoreCase))
            return KitchenThemeId.LiquidGlass;
        return KitchenThemeId.Win11Light;
    }

    // Windows 11 Task View inspired light frosted glass (wallpaper blurs softly through Veil).
    private static readonly KitchenPalette Win11LightPalette = new(
        Id: KitchenThemeId.Win11Light,
        Variant: ThemeVariant.Light,
        BlurTintAbgr: 0x1A_F4_F1_EE,
        Veil: Color.Argb(0x2CEEF2F9),
        Scrim: Color.Argb(0xD8F3F5F9),
        Panel: Color.Argb(0xDDF7F9FC),
        PanelRaised: Color.Argb(0xF5FFFFFF),
        PanelHover: Color.Argb(0xFFFFFFFF),
        PanelPressed: Color.Argb(0xEBE8EDF5),
        CanvasWell: Color.Argb(0x38FFFFFF),
        GridDot: Color.Argb(0x281B2538),
        StrokeSubtle: Color.Argb(0x1F0F172A),
        Stroke: Color.Argb(0x320F172A),
        StrokeStrong: Color.Argb(0x550067C0),
        FocusRing: Color.Argb(0xDD0067C0),
        Ink: Color.Argb(0xFF1A1D24),
        InkMuted: Color.Argb(0xFF565E6E),
        InkFaint: Color.Argb(0xFF838C9E),
        Accent: Color.Argb(0xFF0067C0),
        AccentHover: Color.Argb(0xFF1975C5),
        AccentPressed: Color.Argb(0xFF00559E),
        AccentSoft: Color.Argb(0x1E0067C0),
        OnAccent: Color.Argb(0xFFFFFFFF),
        Fire: Color.Argb(0xFFE85D2A),
        FireHover: Color.Argb(0xFFF26C3B),
        FirePressed: Color.Argb(0xFFD04D1E),
        FireSoft: Color.Argb(0x22E85D2A),
        Green: Color.Argb(0xFF10893E),
        Yellow: Color.Argb(0xFFD99000),
        YellowSoft: Color.Argb(0x28D99000),
        Red: Color.Argb(0xFFD13438),
        RedSoft: Color.Argb(0x22D13438),
        Blue: Color.Argb(0xFF0067C0),
        BlueSoft: Color.Argb(0x1E0067C0),
        Violet: Color.Argb(0xFF744DA9),
        VioletSoft: Color.Argb(0x22744DA9));

    // Windows 11 Dark Acrylic.
    private static readonly KitchenPalette Win11DarkPalette = new(
        Id: KitchenThemeId.Win11Dark,
        Variant: ThemeVariant.Dark,
        BlurTintAbgr: 0x28_18_16_1B,
        Veil: Color.Argb(0x3E121318),
        Scrim: Color.Argb(0xCC111217),
        Panel: Color.Argb(0xD41B1D24),
        PanelRaised: Color.Argb(0xEA252831),
        PanelHover: Color.Argb(0xF52F333F),
        PanelPressed: Color.Argb(0xF51E2028),
        CanvasWell: Color.Argb(0x3015171D),
        GridDot: Color.Argb(0x1CFFFFFF),
        StrokeSubtle: Color.Argb(0x1CFFFFFF),
        Stroke: Color.Argb(0x2EFFFFFF),
        StrokeStrong: Color.Argb(0x5E60CDFF),
        FocusRing: Color.Argb(0xDD60CDFF),
        Ink: Color.Argb(0xFFF6F6F8),
        InkMuted: Color.Argb(0xB8F6F6F8),
        InkFaint: Color.Argb(0x74F6F6F8),
        Accent: Color.Argb(0xFF60CDFF),
        AccentHover: Color.Argb(0xFF7AD6FF),
        AccentPressed: Color.Argb(0xFF47B8ED),
        AccentSoft: Color.Argb(0x2860CDFF),
        OnAccent: Color.Argb(0xFF0C1118),
        Fire: Color.Argb(0xFFFF7A45),
        FireHover: Color.Argb(0xFFFF8F62),
        FirePressed: Color.Argb(0xFFE36432),
        FireSoft: Color.Argb(0x30FF7A45),
        Green: Color.Argb(0xFF5AD08C),
        Yellow: Color.Argb(0xFFF3C350),
        YellowSoft: Color.Argb(0x2EF3C350),
        Red: Color.Argb(0xFFEC6A61),
        RedSoft: Color.Argb(0x2EEC6A61),
        Blue: Color.Argb(0xFF60CDFF),
        BlueSoft: Color.Argb(0x2860CDFF),
        Violet: Color.Argb(0xFFAE90EC),
        VioletSoft: Color.Argb(0x2EAE90EC));

    // Placeholder for future macOS Liquid Glass theme (extra translucent specular surfaces).
    private static readonly KitchenPalette LiquidGlassPlaceholderPalette = Win11LightPalette with
    {
        Id = KitchenThemeId.LiquidGlass,
        BlurTintAbgr = 0x14_FC_F8_F5,
        Veil = Color.Argb(0x22EAF0FA),
        Panel = Color.Argb(0xB8FFFFFF),
        PanelRaised = Color.Argb(0xD8FFFFFF),
        StrokeSubtle = Color.Argb(0x44FFFFFF),
        Stroke = Color.Argb(0x66FFFFFF),
        Accent = Color.Argb(0xFF007AFF),
        AccentHover = Color.Argb(0xFF1A88FF),
        AccentPressed = Color.Argb(0xFF0062CC),
        AccentSoft = Color.Argb(0x20007AFF),
        Blue = Color.Argb(0xFF007AFF),
        BlueSoft = Color.Argb(0x20007AFF),
    };
}
