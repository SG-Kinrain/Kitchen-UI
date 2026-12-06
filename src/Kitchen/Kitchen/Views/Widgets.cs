using Fuju.Styling;
using Fuju;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>Small views every screen builds from: pills, icon buttons, headers, dots.</summary>
public static class W
{
    /// <summary>A clickable pill; the active one glows.</summary>
    public static StackLayout Pill(string text, bool active, Action onClick) =>
        Stack(Text(text).FontSize(12).Foreground(active ? Tokens.Ink : Tokens.InkMuted))
            .Padding(12, 6)
            .CornerRadius(Tokens.RadiusChip)
            .Background(active ? Tokens.FireSoft : Tokens.Panel)
            .Hover(s => s.Background(active ? Tokens.FireSoft : Tokens.PanelRaised).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .OnPointerPressed(_ => onClick())
            .ToolTip(text)
            .TabStop(true);

    /// <summary>An icon-only button; its meaning is the tooltip, never a glyph drawn as text.</summary>
    public static StackLayout IconButton(VectorPath icon, string tip, Action onClick) =>
        Stack(Icon(icon).Width(16).Height(16).Foreground(Tokens.InkMuted))
            .Padding(8)
            .CornerRadius(8)
            .Background(Color.Transparent)
            .Hover(s => s.Background(Tokens.PanelRaised).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .OnPointerPressed(_ => onClick())
            .ToolTip(tip)
            .TabStop(true);

    /// <summary>A small capitalised label above a group.</summary>
    public static TextNode Label(string text) =>
        Text(text).FontSize(11).FontWeight(600).Foreground(Tokens.InkFaint);

    /// <summary>A coloured dot, used for the traffic light and for a step's status.</summary>
    public static StackLayout Dot(Color color, float size = 8) =>
        Stack().Width(size).Height(size).CornerRadius(size / 2f).Background(color);

    /// <summary>An empty state: one line of quiet text.</summary>
    public static TextNode Empty(string text) =>
        Text(text).FontSize(12).Foreground(Tokens.InkFaint);

    /// <summary>A hairline.</summary>
    public static StackLayout Hairline(float width) =>
        Stack().Width(width).Height(1).Background(Tokens.Stroke);
}

