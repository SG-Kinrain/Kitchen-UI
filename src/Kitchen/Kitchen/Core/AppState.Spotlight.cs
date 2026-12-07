using Fuju;

namespace Kitchen.Core;

public sealed partial class AppState
{
    internal nint SpotlightHandle { get; set; }
    internal Func<Task>? SpotlightExitRequested { get; set; }

    /// <summary>Whether the spatial AI-to-human spotlight overlay is showing.</summary>
    [State] public partial bool SpotlightOpen { get; set; }

    /// <summary>Index of the currently active spotlight target in <see cref="Spotlights"/>.</summary>
    [State] public partial int SpotlightIndex { get; set; }

    /// <summary>Ordered sequence of screen spotlight annotations.</summary>
    public StateList<SpotlightTarget> Spotlights { get; } = [];

    /// <summary>Active spotlight target, or null when empty.</summary>
    public SpotlightTarget? CurrentSpotlight =>
        SpotlightIndex >= 0 && SpotlightIndex < Spotlights.Count ? Spotlights[SpotlightIndex] : null;

    /// <summary>Opens the spatial spotlight overlay with one or more target regions.</summary>
    public void ShowSpotlight(IReadOnlyList<SpotlightTarget> targets)
    {
        if (targets.Count == 0)
        {
            DismissSpotlight();
            return;
        }

        Spotlights.ReplaceAll(targets);
        SpotlightIndex = 0;
        if (KitchenOpen)
            RequestCloseKitchen();
        SpotlightOpen = true;
    }

    /// <summary>Advances to the next spotlight target, or dismisses when at the end.</summary>
    public void NextSpotlight()
    {
        if (SpotlightIndex + 1 < Spotlights.Count)
        {
            SpotlightIndex++;
            return;
        }

        DismissSpotlight();
    }

    /// <summary>Steps back to the previous spotlight target.</summary>
    public void PrevSpotlight()
    {
        if (SpotlightIndex > 0)
            SpotlightIndex--;
    }

    /// <summary>Dismisses the spotlight overlay via its fade-out animation when hosted in a window.</summary>
    public void DismissSpotlight()
    {
        if (!SpotlightOpen)
            return;

        if (SpotlightExitRequested is { } exit)
            _ = exit();
        else
            SpotlightOpen = false;
    }

    /// <summary>
    /// Launches a 3-step spatial spotlight preview anchored onto the active desktop window when available,
    /// letting the user verify click-through red framing, arrows, and multi-step transitions before engine wiring.
    /// </summary>
    public void PreviewSpotlightGuide()
    {
        WindowItem? targetWin = Windows.FirstOrDefault(w => w.WasActive && w.Handle != 0)
            ?? Windows.FirstOrDefault(w => w.Handle != 0);

        if (targetWin is not null
            && Desktop.TryGetWindowRect(targetWin.Handle, out int l, out int t, out int r, out int b)
            && (r - l) >= 320 && (b - t) >= 240)
        {
            float w = r - l;
            float h = b - t;
            ShowSpotlight(
            [
                new SpotlightTarget(
                    "demo-1",
                    I18n.T("spotlight.demo.toolbar.title"),
                    I18n.T("spotlight.demo.toolbar.body"),
                    l + (w * 0.14f),
                    t + Math.Min(48f, h * 0.08f),
                    Math.Clamp(w * 0.34f, 180f, 420f),
                    Math.Clamp(h * 0.09f, 44f, 76f),
                    IsScreenPixels: true),
                new SpotlightTarget(
                    "demo-2",
                    I18n.T("spotlight.demo.workspace.title"),
                    I18n.T("spotlight.demo.workspace.body"),
                    l + (w * 0.04f),
                    t + (h * 0.18f),
                    Math.Clamp(w * 0.24f, 180f, 340f),
                    Math.Clamp(h * 0.48f, 160f, 420f),
                    IsScreenPixels: true),
                new SpotlightTarget(
                    "demo-3",
                    I18n.T("spotlight.demo.action.title"),
                    I18n.T("spotlight.demo.action.body"),
                    l + (w * 0.56f),
                    t + (h * 0.72f),
                    Math.Clamp(w * 0.22f, 160f, 300f),
                    Math.Clamp(h * 0.12f, 48f, 88f),
                    IsScreenPixels: true),
            ]);
            return;
        }

        ShowSpotlight(
        [
            new SpotlightTarget("demo-1", I18n.T("spotlight.demo.toolbar.title"), I18n.T("spotlight.demo.toolbar.body"), 220f, 120f, 280f, 56f),
            new SpotlightTarget("demo-2", I18n.T("spotlight.demo.workspace.title"), I18n.T("spotlight.demo.workspace.body"), 120f, 240f, 260f, 320f),
            new SpotlightTarget("demo-3", I18n.T("spotlight.demo.action.title"), I18n.T("spotlight.demo.action.body"), 680f, 520f, 220f, 68f),
        ]);
    }
}
