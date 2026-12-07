using Fuju.Platform;
using Fuju;
using Fuju.Input;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// Small reusable views every screen builds from: pills, icon buttons, section headers, dots, and toasts.
/// Every interactive element carries pointer cursor, hover/pressed/focus-visible states, and eased transitions.
/// </summary>
public static class W
{
    private const StyleProperties InteractiveProps =
        StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Opacity | StyleProperties.Transform;

    /// <summary>A clickable pill with clear active/hover/pressed/focus states.</summary>
    public static StackLayout Pill(string text, bool active, Action onClick, Color? accent = null)
    {
        Color color = accent ?? Tokens.Fire;
        Color activeBg = color.WithAlpha(0.22f);
        Color activeBorder = color.WithAlpha(0.65f);

        return Stack(Text(text).FontSize(12).FontWeight(active ? 600 : 400).Foreground(active ? Tokens.Ink : Tokens.InkMuted))
            .Padding(12, 6)
            .CornerRadius(Tokens.RadiusChip)
            .Background(active ? activeBg : Tokens.PanelRaised)
            .Border(1, active ? activeBorder : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? color.WithAlpha(0.30f) : Tokens.PanelHover)
                .BorderColor(active ? color : Tokens.StrokeStrong)
                .Transition(InteractiveProps, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.96f)
                .Transition(InteractiveProps, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(InteractiveProps, MotionKit.Quick)
            .OnPointerPressed(_ => onClick())
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    onClick();
                }
            })
            .ToolTip(text)
            .TabStop(true);
    }

    /// <summary>An icon-only button; its meaning lives in the tooltip, never drawn as text or emoji.</summary>
    public static StackLayout IconButton(VectorPath icon, string tip, Action onClick, Color? tint = null, bool active = false)
    {
        Color fg = tint ?? (active ? Tokens.Fire : Tokens.InkMuted);
        Color baseBg = active ? (tint ?? Tokens.Fire).WithAlpha(0.18f) : Color.Transparent;

        return Stack(Icon(icon).Width(16).Height(16).Foreground(fg))
            .Padding(8)
            .CornerRadius(9)
            .Background(baseBg)
            .Border(1, active ? fg.WithAlpha(0.45f) : Color.Transparent)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? fg.WithAlpha(0.26f) : Tokens.PanelHover)
                .BorderColor(Tokens.Stroke)
                .Transition(InteractiveProps, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.93f)
                .Transition(InteractiveProps, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(InteractiveProps, MotionKit.Quick)
            .OnPointerPressed(_ => onClick())
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    onClick();
                }
            })
            .ToolTip(tip)
            .TabStop(true);
    }

    /// <summary>An icon-only pill button with a subtle surface, ideal for compact toolbar controls.</summary>
    public static StackLayout IconChip(VectorPath icon, string tip, bool active, Action onClick, Color? accent = null)
    {
        Color color = accent ?? Tokens.Fire;
        return Stack(Icon(icon).Width(15).Height(15).Foreground(active ? color : Tokens.InkMuted))
            .Padding(10, 6)
            .CornerRadius(Tokens.RadiusChip)
            .Background(active ? color.WithAlpha(0.20f) : Tokens.PanelRaised)
            .Border(1, active ? color.WithAlpha(0.60f) : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? color.WithAlpha(0.28f) : Tokens.PanelHover)
                .BorderColor(active ? color : Tokens.StrokeStrong)
                .Transition(InteractiveProps, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.95f)
                .Transition(InteractiveProps, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(InteractiveProps, MotionKit.Quick)
            .OnPointerPressed(_ => onClick())
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    onClick();
                }
            })
            .ToolTip(tip)
            .TabStop(true);
    }

    /// <summary>A small section heading above a group.</summary>
    public static TextNode Label(string text) =>
        Text(text).FontSize(11).FontWeight(600).Foreground(Tokens.InkFaint);

    /// <summary>A reactive section heading that updates when the language changes.</summary>
    public static TextNode Label(Func<string> text) =>
        Text(text).FontSize(11).FontWeight(600).Foreground(Tokens.InkFaint);

    /// <summary>A coloured status dot.</summary>
    public static StackLayout Dot(Color color, float size = 8) =>
        Stack().Width(size).Height(size).CornerRadius(size / 2f).Background(color);

    /// <summary>An empty state with a quiet icon and one line of copy.</summary>
    public static RowLayout Empty(string text, VectorPath? icon = null) =>
        Row(
                icon is { } glyph
                    ? (Node)Icon(glyph).Width(15).Height(15).Foreground(Tokens.InkFaint)
                    : W.Dot(Tokens.StrokeStrong, 6),
                Text(text).FontSize(12).Foreground(Tokens.InkFaint))
            .Gap(8)
            .AlignItems(Align.Center);

    /// <summary>A hairline divider.</summary>
    public static StackLayout Hairline(float width) =>
        Stack().Width(width).Height(1).Background(Tokens.StrokeSubtle);

    /// <summary>A horizontal scroll container that smoothly turns vertical mouse-wheel input into horizontal scrolling.</summary>
    public static ScrollViewNode HorizontalScroll(Node content)
    {
        ScrollViewNode? scroller = null;
        scroller = ScrollView(content, ScrollAxes.Horizontal)
            .ScrollBars(true)
            .OnScroll(e =>
            {
                if (e.Handled || scroller is null)
                    return;
                if ((e.Modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0)
                    return;
                if (Math.Abs(e.DeltaX) >= 0.01f || Math.Abs(e.DeltaY) < 0.01f)
                    return;
                if (scroller.MaxScrollOffset.X <= 0f)
                    return;

                scroller.ScrollBy(e.DeltaY, 0f, animate: !e.IsPrecise);
                e.Handled = true;
            });
        return scroller;
    }
}
