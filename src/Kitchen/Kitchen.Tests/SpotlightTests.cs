using Fuju;
using Fuju.Input;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>Covers the AI-to-human spatial spotlight overlay: step navigation, HUD controls, Escape, and multi-resolution mounts.</summary>
[TestClass]
public sealed class SpotlightTests
{
    [TestMethod]
    public void SpotlightStepNavigationAdvancesAndDismissesAtEnd()
    {
        var state = new AppState { KitchenOpen = true };
        state.ShowSpotlight(
        [
            new SpotlightTarget("s1", "Step 1", "Click file", 100, 80, 200, 44),
            new SpotlightTarget("s2", "Step 2", "Click export", 420, 300, 140, 48),
        ]);

        Assert.IsFalse(state.KitchenOpen, "opening spotlight dismisses kitchen");
        Assert.IsTrue(state.SpotlightOpen);
        Assert.AreEqual(0, state.SpotlightIndex);
        Assert.AreEqual("s1", state.CurrentSpotlight?.Id);

        state.NextSpotlight();
        Assert.AreEqual(1, state.SpotlightIndex);
        Assert.AreEqual("s2", state.CurrentSpotlight?.Id);

        state.PrevSpotlight();
        Assert.AreEqual(0, state.SpotlightIndex);

        state.NextSpotlight();
        state.NextSpotlight();
        Assert.IsFalse(state.SpotlightOpen, "advancing past final step dismisses spotlight");
    }

    [TestMethod]
    public void SpotlightViewControlsStepAndDismissCleanly()
    {
        var state = new AppState();
        state.ShowSpotlight(
        [
            new SpotlightTarget("a", "Toolbar", "Click button", 180, 120, 220, 52),
            new SpotlightTarget("b", "Canvas", "Confirm here", 520, 360, 180, 64),
        ]);

        using UITest ui = UITest.Mount(() => new SpotlightView(state), new Size(1280, 820));
        ui.AdvanceTime(TimeSpan.FromMilliseconds(260));

        Node canvas = ui.FindByTestId("spotlight-canvas");
        Assert.IsTrue(canvas.Bounds.Width >= 1200f && canvas.Bounds.Height >= 700f, $"spotlight canvas must stretch full screen, got {canvas.Bounds}");
        Node hud = ui.FindByTestId("spotlight-hud");
        Assert.IsTrue(hud.BoundsInWindow.X > 0f && hud.BoundsInWindow.Y > 0f, $"HUD bounds must match positioned coordinates, got {hud.BoundsInWindow}");
        Assert.IsNotNull(ui.FindByTestId("spotlight-next"));
        Assert.IsNotNull(ui.FindByTestId("spotlight-close"));

        ui.Click(ui.FindByTestId("spotlight-next"));
        ui.AdvanceTime(TimeSpan.FromMilliseconds(300));
        Assert.AreEqual(1, state.SpotlightIndex);
        Assert.IsNotNull(ui.FindByTestId("spotlight-prev"));

        ui.Click(ui.FindByTestId("spotlight-prev"));
        ui.AdvanceTime(TimeSpan.FromMilliseconds(300));
        Assert.AreEqual(0, state.SpotlightIndex);

        Assert.IsTrue(ui.Press(Key.Escape));
        Assert.IsFalse(state.SpotlightOpen);
    }

    [TestMethod]
    public void PreviewSpotlightGuideMountsAt720pAnd4K()
    {
        var state = new AppState();
        state.PreviewSpotlightGuide();
        Assert.IsTrue(state.SpotlightOpen);
        Assert.IsTrue(state.Spotlights.Count >= 2);

        using (UITest ui720 = UITest.Mount(() => new SpotlightView(state), new Size(1280, 720)))
        {
            ui720.AdvanceTime(TimeSpan.FromMilliseconds(260));
            Assert.IsNotNull(ui720.FindByTestId("spotlight-next"));
        }

        using (UITest ui4k = UITest.Mount(() => new SpotlightView(state), new Size(3840, 2160)))
        {
            ui4k.AdvanceTime(TimeSpan.FromMilliseconds(260));
            Assert.IsNotNull(ui4k.FindByTestId("spotlight-close"));
        }
    }
}
