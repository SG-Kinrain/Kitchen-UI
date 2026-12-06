using Fuju;
using Fuju.Graphics;
using Kitchen.Core;

namespace Kitchen.Views;

/// <summary>
/// Schematic previews, drawn by the interface itself: a snapshot is a picture of what it is, not a label. Real
/// thumbnails arrive with the desktop adapter (a window capture, a bitmap from the clipboard); until then these
/// carry the shape and the colour of the thing so the countertop can be read at a glance.
/// </summary>
public static class Thumbnails
{
    /// <summary>Paints a preview of a snapshot in the canvas's whole area.</summary>
    public static void Paint(CanvasContext canvas, SnapshotKind kind, string seed, Color tint)
    {
        Size size = canvas.Size;
        var all = new Rect(0, 0, size.Width, size.Height);
        canvas.FillRect(all, Tokens.PanelRaised);

        float w = size.Width;
        float h = size.Height;
        float r = Math.Min(w, h);

        switch (kind)
        {
            case SnapshotKind.Image:
                // A photograph: a horizon, a sun, and a dune, in the accent of the snapshot.
                canvas.FillRect(all, tint.WithAlpha(0.18f));
                canvas.FillCircle(new Point(w * 0.74f, h * 0.3f), r * 0.11f, tint.WithAlpha(0.85f));
                var hill = canvas.NewPath();
                hill.MoveTo(0, h * 0.86f);
                hill.CubicTo(w * 0.28f, h * 0.52f, w * 0.52f, h * 0.98f, w, h * 0.62f);
                hill.LineTo(w, h).LineTo(0, h);
                canvas.FillPath(hill, tint.WithAlpha(0.5f));
                break;

            case SnapshotKind.Text:
                // Lines of text, proportional to the seeded length.
                int lines = 3 + (Math.Abs(seed.GetHashCode() % 3));
                for (int i = 0; i < lines; i++)
                {
                    float y = h * (0.24f + (i * 0.19f));
                    float width = w * (0.78f - (i * 0.09f));
                    canvas.FillRect(new Rect(w * 0.11f, y, width, Math.Max(2f, h * 0.055f)), Tokens.InkFaint.WithAlpha(0.5f));
                }

                break;

            case SnapshotKind.Link:
                // A browser: a chrome bar, then a page block.
                canvas.FillRect(new Rect(0, 0, w, h * 0.18f), tint.WithAlpha(0.35f));
                canvas.FillCircle(new Point(w * 0.06f, h * 0.09f), 2f, Tokens.Ink.WithAlpha(0.55f));
                canvas.FillCircle(new Point(w * 0.11f, h * 0.09f), 2f, Tokens.Ink.WithAlpha(0.35f));
                canvas.FillRect(new Rect(w * 0.18f, h * 0.05f, w * 0.7f, h * 0.08f), Tokens.InkFaint.WithAlpha(0.25f));
                canvas.FillRect(new Rect(w * 0.1f, h * 0.28f, w * 0.8f, h * 0.1f), Tokens.InkFaint.WithAlpha(0.3f));
                canvas.FillRect(new Rect(w * 0.1f, h * 0.46f, w * 0.55f, h * 0.08f), Tokens.InkFaint.WithAlpha(0.22f));
                canvas.FillRect(new Rect(w * 0.1f, h * 0.64f, w * 0.68f, h * 0.08f), Tokens.InkFaint.WithAlpha(0.22f));
                break;

            case SnapshotKind.File:
                // A folder with a sheet coming out of it.
                canvas.FillRect(new Rect(w * 0.14f, h * 0.24f, w * 0.72f, h * 0.58f), tint.WithAlpha(0.28f));
                canvas.FillRect(new Rect(w * 0.14f, h * 0.16f, w * 0.34f, h * 0.14f), tint.WithAlpha(0.42f));
                canvas.FillRect(new Rect(w * 0.34f, h * 0.3f, w * 0.36f, h * 0.46f), Tokens.PanelRaised);
                canvas.FillRect(new Rect(w * 0.38f, h * 0.38f, w * 0.28f, h * 0.03f), Tokens.InkFaint.WithAlpha(0.6f));
                canvas.FillRect(new Rect(w * 0.38f, h * 0.46f, w * 0.28f, h * 0.03f), Tokens.InkFaint.WithAlpha(0.4f));
                break;

            case SnapshotKind.Step:
                // A flow: two nodes and a line.
                canvas.StrokePolyline([
                    new Point(w * 0.2f, h * 0.5f), new Point(w * 0.5f, h * 0.5f), new Point(w * 0.8f, h * 0.5f),
                ], Tokens.InkFaint.WithAlpha(0.5f), 1.5f);
                canvas.FillCircle(new Point(w * 0.2f, h * 0.5f), r * 0.1f, tint);
                canvas.FillCircle(new Point(w * 0.52f, h * 0.5f), r * 0.07f, tint.WithAlpha(0.7f));
                canvas.FillCircle(new Point(w * 0.8f, h * 0.5f), r * 0.1f, tint.WithAlpha(0.5f));
                break;
        }
    }

    /// <summary>Paints a schematic window: a title bar with dots and content lines, in the app's accent.</summary>
    public static void PaintWindow(CanvasContext canvas, Color tint)
    {
        Size size = canvas.Size;
        float w = size.Width;
        float h = size.Height;
        canvas.FillRect(new Rect(0, 0, w, h), Tokens.PanelRaised);
        canvas.FillRect(new Rect(0, 0, w, h * 0.2f), tint.WithAlpha(0.3f));
        canvas.FillCircle(new Point(w * 0.06f, h * 0.1f), 1.8f, Tokens.Ink.WithAlpha(0.6f));
        canvas.FillCircle(new Point(w * 0.1f, h * 0.1f), 1.8f, Tokens.Ink.WithAlpha(0.4f));
        canvas.FillRect(new Rect(w * 0.3f, h * 0.35f, w * 0.55f, h * 0.08f), Tokens.InkFaint.WithAlpha(0.35f));
        canvas.FillRect(new Rect(w * 0.3f, h * 0.52f, w * 0.4f, h * 0.07f), Tokens.InkFaint.WithAlpha(0.22f));
        canvas.FillRect(new Rect(w * 0.3f, h * 0.68f, w * 0.48f, h * 0.07f), Tokens.InkFaint.WithAlpha(0.22f));
        canvas.FillRect(new Rect(0, h * 0.2f, w * 0.22f, h * 0.8f), Tokens.InkFaint.WithAlpha(0.12f));
    }

    /// <summary>A stable colour for a seed: the same item always looks the same.</summary>
    public static Color TintFor(string seed)
    {
        int hash = 0;
        foreach (char ch in seed)
            hash = ((hash * 31) + ch) & 0x7FFFFFFF;

        return (hash % 5) switch
        {
            0 => Tokens.Fire,
            1 => Tokens.Blue,
            2 => Tokens.Violet,
            3 => Tokens.Green,
            _ => Tokens.Yellow,
        };
    }
}
