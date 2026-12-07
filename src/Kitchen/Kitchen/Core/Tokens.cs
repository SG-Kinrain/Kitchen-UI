using Fuju;
using Fuju.Theming;

namespace Kitchen.Core;

/// <summary>
/// Semantic colour and layout tokens resolved from the active <see cref="ThemeManager.Current"/> palette.
/// </summary>
public static class Tokens
{
    private static KitchenPalette P => ThemeManager.Current;

    public static ThemeVariant Variant => P.Variant;
    public static uint BlurTintAbgr => P.BlurTintAbgr;

    // ---- Surfaces ----
    public static Color Scrim => P.Scrim;
    public static Color Veil => P.Veil;
    public static Color Panel => P.Panel;
    public static Color PanelRaised => P.PanelRaised;
    public static Color PanelHover => P.PanelHover;
    public static Color PanelPressed => P.PanelPressed;
    public static Color CanvasWell => P.CanvasWell;
    public static Color GridDot => P.GridDot;

    // ---- Hairlines & Focus ----
    public static Color StrokeSubtle => P.StrokeSubtle;
    public static Color Stroke => P.Stroke;
    public static Color StrokeStrong => P.StrokeStrong;
    public static Color FocusRing => P.FocusRing;

    // ---- Ink Ramp ----
    public static Color Ink => P.Ink;
    public static Color InkMuted => P.InkMuted;
    public static Color InkFaint => P.InkFaint;

    // ---- Accents ----
    public static Color Accent => P.Accent;
    public static Color AccentHover => P.AccentHover;
    public static Color AccentPressed => P.AccentPressed;
    public static Color AccentSoft => P.AccentSoft;
    public static Color OnAccent => P.OnAccent;

    public static Color Fire => P.Fire;
    public static Color FireHover => P.FireHover;
    public static Color FirePressed => P.FirePressed;
    public static Color FireSoft => P.FireSoft;

    public static Color Green => P.Green;
    public static Color Yellow => P.Yellow;
    public static Color YellowSoft => P.YellowSoft;
    public static Color Red => P.Red;
    public static Color RedSoft => P.RedSoft;
    public static Color Blue => P.Blue;
    public static Color BlueSoft => P.BlueSoft;
    public static Color Violet => P.Violet;
    public static Color VioletSoft => P.VioletSoft;

    // ---- Measures ----
    public const float RadiusPanel = 14f;
    public const float RadiusCardPanel = 20f;
    public const float RadiusCard = 10f;
    public const float RadiusChip = 999f;
    public const float RailWidth = 64f;
    public const float RightPanelWidth = 292f;
    public const float RightDockWidth = 48f;
    public const float TopBarHeight = 146f;
    public const float WindowThumbHeight = 88f;
    public const float TrayHeight = 186f;
    public const float PetWindowWidth = 340f;
    public const float PetWindowHeight = 320f;
}
