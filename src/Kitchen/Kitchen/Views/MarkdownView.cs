using System.Text;
using System.Text.RegularExpressions;
using Fuju;
using Fuju.Fluent;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// Lightweight, Native AOT-safe Markdown block renderer for model replies in FlowScreen and OutputCard.
/// Supports headings (#/##/###), fenced code blocks (```), blockquotes (>), bullet/numbered lists,
/// horizontal rules (---), and cleans inline emphasis markers (** / __) for natural wrapping.
/// </summary>
internal static partial class MarkdownView
{
    public static Node Render(string markdown, Color? inkColor = null, Color? mutedColor = null, float fontSize = 12f)
    {
        Color ink = inkColor ?? Tokens.Ink;
        Color muted = mutedColor ?? Tokens.InkMuted;
        if (string.IsNullOrWhiteSpace(markdown))
            return Stack();

        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blocks = new List<Node>();
        var para = new StringBuilder();
        var code = new StringBuilder();
        bool inCode = false;
        string codeLang = string.Empty;

        void FlushParagraph()
        {
            if (para.Length == 0)
                return;
            string text = CleanInline(para.ToString().Trim());
            para.Clear();
            if (text.Length > 0)
                blocks.Add(Text(text).FontSize(fontSize).Foreground(ink).Wrap());
        }

        void FlushCode()
        {
            string codeText = code.ToString().TrimEnd('\n');
            code.Clear();
            if (codeText.Length == 0 && codeLang.Length == 0)
                return;

            var inner = new List<Node>();
            if (codeLang.Length > 0)
            {
                inner.Add(Text(codeLang)
                    .FontSize(10f)
                    .FontWeight(600)
                    .Foreground(Tokens.InkFaint));
            }
            inner.Add(Text(codeText)
                .FontSize(fontSize - 0.5f)
                .Foreground(ink)
                .Wrap());

            blocks.Add(
                Column(inner.ToArray())
                    .Gap(4)
                    .Padding(10, 8)
                    .CornerRadius(8)
                    .Background(Tokens.CanvasWell)
                    .Border(1, Tokens.StrokeSubtle)
                    .AlignItems(Align.Stretch));
            codeLang = string.Empty;
        }

        foreach (string raw in lines)
        {
            string trimmed = raw.Trim();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                if (!inCode)
                {
                    FlushParagraph();
                    inCode = true;
                    codeLang = trimmed[3..].Trim();
                }
                else
                {
                    inCode = false;
                    FlushCode();
                }
                continue;
            }

            if (inCode)
            {
                code.AppendLine(raw);
                continue;
            }

            if (trimmed.Length == 0)
            {
                FlushParagraph();
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                blocks.Add(W.Hairline(9999));
                continue;
            }

            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(Text(CleanInline(trimmed[4..].Trim()))
                    .FontSize(fontSize + 1f)
                    .FontWeight(700)
                    .Foreground(ink)
                    .Wrap());
                continue;
            }

            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(Text(CleanInline(trimmed[3..].Trim()))
                    .FontSize(fontSize + 2f)
                    .FontWeight(700)
                    .Foreground(ink)
                    .Wrap());
                continue;
            }

            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(Text(CleanInline(trimmed[2..].Trim()))
                    .FontSize(fontSize + 3f)
                    .FontWeight(700)
                    .Foreground(ink)
                    .Wrap());
                continue;
            }

            if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(
                    Stack(
                            Text(CleanInline(trimmed[2..].Trim()))
                                .FontSize(fontSize)
                                .Foreground(muted)
                                .Wrap())
                        .Padding(10, 4, 4, 4)
                        .Border(new Insets(3, 0, 0, 0), Tokens.Accent));
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                FlushParagraph();
                blocks.Add(
                    Row(
                            Text("•").FontSize(fontSize).FontWeight(700).Foreground(Tokens.Accent),
                            Text(CleanInline(trimmed[2..].Trim())).FontSize(fontSize).Foreground(ink).Wrap().Grow())
                        .Gap(7)
                        .AlignItems(Align.Start));
                continue;
            }

            Match numMatch = NumberedListRegex().Match(trimmed);
            if (numMatch.Success)
            {
                FlushParagraph();
                string num = numMatch.Groups[1].Value + ".";
                string itemText = CleanInline(numMatch.Groups[2].Value.Trim());
                blocks.Add(
                    Row(
                            Text(num).FontSize(fontSize).FontWeight(600).Foreground(Tokens.Accent),
                            Text(itemText).FontSize(fontSize).Foreground(ink).Wrap().Grow())
                        .Gap(6)
                        .AlignItems(Align.Start));
                continue;
            }

            if (para.Length > 0)
                para.Append(' ');
            para.Append(trimmed);
        }

        if (inCode)
            FlushCode();
        FlushParagraph();

        return Column(blocks.ToArray())
            .Gap(6)
            .AlignItems(Align.Stretch);
    }

    private static string CleanInline(string text)
    {
        text = BoldStarRegex().Replace(text, "$1");
        text = BoldUnderRegex().Replace(text, "$1");
        text = LinkRegex().Replace(text, "$1 ($2)");
        return text;
    }

    [GeneratedRegex(@"^(\d+)\.\s+(.+)$")]
    private static partial Regex NumberedListRegex();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex BoldStarRegex();

    [GeneratedRegex(@"__([^_]+)__")]
    private static partial Regex BoldUnderRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex LinkRegex();
}
