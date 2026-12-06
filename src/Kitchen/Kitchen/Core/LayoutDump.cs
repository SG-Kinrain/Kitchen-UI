using System.Globalization;
using System.Text;
using Fuju;

namespace Kitchen.Core;

/// <summary>
/// Writes a component's laid-out tree to a file, for the times a screenshot cannot say why something is in the
/// wrong place. Development only: nothing in the product calls it outside <c>KITCHEN_UI_DEMO</c>.
/// </summary>
public static class LayoutDump
{
    /// <summary>Writes <paramref name="root"/> and its descendants to the temporary directory.</summary>
    public static void Write(Node root, string name)
    {
        try
        {
            var text = new StringBuilder();
            Walk(root, 0, text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), name + ".txt"), text.ToString());
        }
        catch
        {
            // Diagnostics only: a dump that fails must never take the interface with it.
        }
    }

    private static void Walk(Node node, int depth, StringBuilder text)
    {
        if (depth > 7)
            return;

        text.Append(' ', depth * 2)
            .Append(node.GetType().Name)
            .Append("  x=").Append(node.Bounds.X.ToString("0", CultureInfo.InvariantCulture))
            .Append(" y=").Append(node.Bounds.Y.ToString("0", CultureInfo.InvariantCulture))
            .Append(" w=").Append(node.Bounds.Width.ToString("0", CultureInfo.InvariantCulture))
            .Append(" h=").Append(node.Bounds.Height.ToString("0", CultureInfo.InvariantCulture))
            .AppendLine();

        foreach (Node child in node.Children)
            Walk(child, depth + 1, text);
    }
}
