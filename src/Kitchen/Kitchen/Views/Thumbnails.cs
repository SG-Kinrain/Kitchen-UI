using Fuju;
using Fuju.Graphics;
using Kitchen.Core;

namespace Kitchen.Views;

/// <summary>
/// Explorer-style schematic previews drawn cleanly on the GPU when no live raster bitmap is attached.
/// Renders actual text snippets for text snapshots, browser cards for links, file-tile thumbnails for files,
/// miniature node graphs for steps, and window mockups for windows. Adapts automatically to light &amp; dark themes.
/// </summary>
public static class Thumbnails
{
    /// <summary>Paints a rich preview for a snapshot or card.</summary>
    public static void Paint(CanvasContext canvas, SnapshotKind kind, string title, Color tint, string body = "")
    {
        Size size = canvas.Size;
        float w = size.Width;
        float h = size.Height;
        if (w < 4f || h < 4f)
            return;

        bool dark = Tokens.Variant == Fuju.Theming.ThemeVariant.Dark;
        Color paper = dark ? Color.Argb(0xFF1F222B) : Color.Argb(0xFFF6F8FC);
        Color headerBg = dark ? Color.Argb(0xFF282C38) : Color.Argb(0xFFE9EEF7);
        Color barMuted = dark ? Color.Argb(0x45FFFFFF) : Color.Argb(0x321B2538);
        Color textInk = dark ? Color.Argb(0xD8F2F4F8) : Color.Argb(0xD81E2430);
        Color textSub = dark ? Color.Argb(0x90F2F4F8) : Color.Argb(0x88424B5E);

        var all = new Rect(0, 0, w, h);
        canvas.FillRect(all, paper);

        float r = Math.Min(w, h);

        switch (kind)
        {
            case SnapshotKind.Image:
                // Scenic graphic thumbnail with warm sun, layered hills and subtle sky band.
                canvas.FillRect(all, tint.WithAlpha(dark ? 0.24f : 0.16f));
                canvas.FillRect(new Rect(0, 0, w, h * 0.55f), tint.WithAlpha(dark ? 0.14f : 0.10f));
                canvas.FillCircle(new Point(w * 0.72f, h * 0.30f), r * 0.14f, tint.WithAlpha(0.92f));

                var backHill = canvas.NewPath();
                backHill.MoveTo(0, h * 0.72f);
                backHill.CubicTo(w * 0.32f, h * 0.44f, w * 0.62f, h * 0.78f, w, h * 0.54f);
                backHill.LineTo(w, h).LineTo(0, h);
                canvas.FillPath(backHill, tint.WithAlpha(dark ? 0.42f : 0.32f));

                var frontHill = canvas.NewPath();
                frontHill.MoveTo(0, h * 0.88f);
                frontHill.CubicTo(w * 0.30f, h * 0.62f, w * 0.68f, h * 0.94f, w, h * 0.70f);
                frontHill.LineTo(w, h).LineTo(0, h);
                canvas.FillPath(frontHill, tint.WithAlpha(dark ? 0.68f : 0.56f));
                break;

            case SnapshotKind.Text:
                // Miniature document page with actual text content preview (like Windows Explorer preview pane).
                canvas.FillRect(new Rect(0, 0, 4f, h), tint.WithAlpha(0.85f));
                string content = string.IsNullOrWhiteSpace(body) ? title : body;
                string[] rawLines = content.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                float lineY = 8f;
                int maxLines = Math.Max(2, (int)((h - 14f) / 14f));
                int drawn = 0;

                foreach (string raw in rawLines)
                {
                    if (drawn >= maxLines)
                        break;
                    string line = raw.Trim();
                    int maxChars = Math.Max(10, (int)((w - 18f) / 6.2f));
                    while (line.Length > 0 && drawn < maxLines)
                    {
                        string slice = line.Length > maxChars ? line[..maxChars] : line;
                        line = line.Length > maxChars ? line[maxChars..] : string.Empty;
                        canvas.DrawText(slice, new Point(10f, lineY), drawn == 0 ? textInk : textSub, 9.5f, drawn == 0 ? 600 : 400);
                        lineY += 13.5f;
                        drawn++;
                    }
                }

                break;

            case SnapshotKind.Link:
                // Miniature browser page preview with URL bar + readable title/domain.
                float barH = Math.Max(16f, h * 0.24f);
                canvas.FillRect(new Rect(0, 0, w, barH), headerBg);
                canvas.FillCircle(new Point(8f, barH * 0.5f), 2.3f, Tokens.Red.WithAlpha(0.75f));
                canvas.FillCircle(new Point(15f, barH * 0.5f), 2.3f, Tokens.Yellow.WithAlpha(0.8f));
                canvas.FillCircle(new Point(22f, barH * 0.5f), 2.3f, Tokens.Green.WithAlpha(0.75f));
                canvas.FillRoundedRect(new Rect(30f, 3.5f, Math.Max(24f, w - 38f), barH - 7f), new CornerRadii(4f), paper);

                string urlText = string.IsNullOrWhiteSpace(body) ? "tab://" + title : body;
                string host = urlText.Replace("https://", string.Empty).Replace("http://", string.Empty);
                int urlMax = Math.Max(8, (int)((w - 44f) / 5.5f));
                if (host.Length > urlMax)
                    host = host[..urlMax] + "…";
                canvas.DrawText(host, new Point(34f, 4.5f), textSub, 8.5f, 400);

                // Page hero band + title.
                canvas.FillRoundedRect(new Rect(8f, barH + 7f, w - 16f, Math.Max(18f, h * 0.30f)), new CornerRadii(5f), tint.WithAlpha(dark ? 0.28f : 0.16f));
                string pageTitle = title.Length > 22 ? title[..22] + "…" : title;
                canvas.DrawText(pageTitle, new Point(13f, barH + 11f), textInk, 10f, 600);
                canvas.FillRoundedRect(new Rect(8f, barH + h * 0.44f, w * 0.62f, 5f), new CornerRadii(2.5f), barMuted);
                canvas.FillRoundedRect(new Rect(8f, barH + h * 0.58f, w * 0.44f, 5f), new CornerRadii(2.5f), barMuted);
                break;

            case SnapshotKind.Folder:
                // Win11-style yellow/amber folder icon preview with crisp tab & folder body.
                float fw = Math.Min(w * 0.56f, h * 0.86f);
                float fh = fw * 0.72f;
                float fx = (w - fw) * 0.5f;
                float fy = ((h - fh) * 0.5f) + 2f;
                Color tabColor = Color.Argb(0xFFE09F1F);
                Color frontColor = Color.Argb(0xFFF6C244);
                Color innerSheet = dark ? Color.Argb(0xFFE9EDF5) : Color.White;
                canvas.FillRoundedRect(new Rect(fx, fy - (fh * 0.14f), fw * 0.44f, fh * 0.34f), new CornerRadii(5f), tabColor);
                canvas.FillRoundedRect(new Rect(fx + (fw * 0.08f), fy - (fh * 0.05f), fw * 0.84f, fh * 0.30f), new CornerRadii(3f), innerSheet);
                canvas.FillRoundedRect(new Rect(fx, fy, fw, fh), new CornerRadii(6f), frontColor);
                canvas.FillRoundedRect(new Rect(fx + 6f, fy + fh - 9f, fw * 0.42f, 3.5f), new CornerRadii(1.75f), Color.Argb(0x55734E00));
                break;

            case SnapshotKind.File:
                // Explorer tile style: document sheet with folded corner + crisp extension badge (PSD / PNG / CS / ...).
                string ext = Path.GetExtension(title).TrimStart('.').ToUpperInvariant();
                if (ext.Length == 0)
                    ext = "FILE";
                if (ext.Length > 5)
                    ext = ext[..5];

                float docW = Math.Min(w * 0.46f, h * 0.62f);
                float docH = Math.Min(h * 0.74f, docW * 1.24f);
                float docX = (w - docW) * 0.5f;
                float docY = (h - docH) * 0.5f;
                Color sheetBg = dark ? Color.Argb(0xFF2B303D) : Color.White;
                canvas.DrawRect(new Rect(docX, docY, docW, docH), sheetBg, tint.WithAlpha(0.55f), 1.3f, new CornerRadii(6f));
                canvas.FillRect(new Rect(docX + 6f, docY + 10f, docW - 12f, 3.5f), barMuted);
                canvas.FillRect(new Rect(docX + 6f, docY + 17f, (docW - 12f) * 0.7f, 3.5f), barMuted);

                Size extSz = canvas.MeasureText(ext, 10f, 700);
                float badgeW = Math.Max(extSz.Width + 12f, docW * 0.76f);
                float badgeH = extSz.Height + 6f;
                float badgeX = (w - badgeW) * 0.5f;
                float badgeY = docY + docH - badgeH - 6f;
                canvas.FillRoundedRect(new Rect(badgeX, badgeY, badgeW, badgeH), new CornerRadii(4f), tint);
                canvas.DrawText(ext, new Point(badgeX + ((badgeW - extSz.Width) * 0.5f), badgeY + 3f), Color.White, 10f, 700);
                break;

            case SnapshotKind.Step:
                // Miniature execution trajectory graph.
                float midY = h * 0.52f;
                canvas.StrokePolyline([
                    new Point(w * 0.16f, midY),
                    new Point(w * 0.50f, midY),
                    new Point(w * 0.84f, midY),
                ], tint.WithAlpha(0.55f), 2f);
                canvas.FillCircle(new Point(w * 0.16f, midY), r * 0.09f, tint);
                canvas.FillCircle(new Point(w * 0.50f, midY), r * 0.11f, tint);
                canvas.FillCircle(new Point(w * 0.84f, midY), r * 0.08f, tint.WithAlpha(0.55f));
                string stepTitle = title.Length > 20 ? title[..20] + "…" : title;
                canvas.DrawText(stepTitle, new Point(8f, 8f), textInk, 9.5f, 600);
                break;
        }
    }

    /// <summary>Paints a clean OS-window fallback preview when PrintWindow has no bitmap.</summary>
    public static void PaintWindow(CanvasContext canvas, Color tint, string appName = "")
    {
        Size size = canvas.Size;
        float w = size.Width;
        float h = size.Height;
        bool dark = Tokens.Variant == Fuju.Theming.ThemeVariant.Dark;
        Color body = dark ? Color.Argb(0xFF1F222B) : Color.White;
        Color chrome = dark ? Color.Argb(0xFF282C37) : Color.Argb(0xFFEDF1F8);
        Color sidebar = dark ? Color.Argb(0xFF242834) : Color.Argb(0xFFF5F7FB);
        Color bar = dark ? Color.Argb(0x38FFFFFF) : Color.Argb(0x261B2538);
        Color ink = dark ? Color.Argb(0xD8F2F4F8) : Color.Argb(0xD81E2430);

        canvas.FillRect(new Rect(0, 0, w, h), body);
        canvas.FillRect(new Rect(0, 0, w, h * 0.18f), chrome);
        canvas.FillRect(new Rect(0, h * 0.18f, w * 0.24f, h * 0.82f), sidebar);
        canvas.FillRect(new Rect(w * 0.30f, h * 0.30f, w * 0.56f, h * 0.10f), tint.WithAlpha(0.28f));
        canvas.FillRect(new Rect(w * 0.30f, h * 0.48f, w * 0.48f, h * 0.07f), bar);
        canvas.FillRect(new Rect(w * 0.30f, h * 0.62f, w * 0.38f, h * 0.07f), bar);
        canvas.FillRect(new Rect(w * 0.30f, h * 0.76f, w * 0.52f, h * 0.07f), bar);
        if (!string.IsNullOrWhiteSpace(appName))
        {
            int maxChars = Math.Max(6, (int)((w * 0.62f) / 6f));
            string label = appName.Length > maxChars ? appName[..maxChars] + "…" : appName;
            canvas.DrawText(label, new Point(w * 0.30f, h * 0.25f), ink, 9.5f, 600);
        }
    }

    /// <summary>A stable colour for a seed so each item keeps a consistent identity.</summary>
    public static Color TintFor(string seed)
    {
        int hash = 0;
        foreach (char ch in seed)
            hash = ((hash * 31) + ch) & 0x7FFFFFFF;

        return (hash % 5) switch
        {
            0 => Tokens.Blue,
            1 => Tokens.Fire,
            2 => Tokens.Violet,
            3 => Tokens.Green,
            _ => Tokens.Yellow,
        };
    }
}
