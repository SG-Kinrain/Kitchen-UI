using Fuju;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>Gesture-level behaviour: a card follows the pointer, and Ctrl + wheel flips the screens.</summary>
[TestClass]
public sealed class GestureTests
{
    [TestMethod]
    public void ACardCanBeDraggedAroundTheCountertop()
    {
        var state = new AppState();
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("snap-" + state.Snapshots[0].Id));
        ui.RunUntilIdle();
        Node card = ui.FindByTestId("card-" + state.Cards[0].Id);
        float beforeX = state.Cards[0].X;
        float beforeY = state.Cards[0].Y;

        ui.Drag(card, new Point(card.Bounds.X + card.Bounds.Width / 2 + 120, card.Bounds.Y + card.Bounds.Height / 2 + 70));
        ui.RunUntilIdle();

        Assert.AreNotEqual(beforeX, state.Cards[0].X, "the card moved across");
        Assert.AreNotEqual(beforeY, state.Cards[0].Y, "and down");
    }

    [TestMethod]
    public void CtrlWheelFlipsTheScreensAndWheelAloneDoesNot()
    {
        var state = new AppState();
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Window.Scroll(new ScrollEvent(new Point(600, 300), 0, 120) { Modifiers = KeyModifiers.None });
        ui.RunUntilIdle();
        Assert.AreEqual(0, state.ScreenIndex, "a wheel without Ctrl does not flip");

        ui.Window.Scroll(new ScrollEvent(new Point(600, 300), 0, 120) { Modifiers = KeyModifiers.Control });
        ui.RunUntilIdle();
        Assert.AreEqual(1, state.ScreenIndex, "Ctrl + wheel down goes to the flow screen");

        ui.Window.Scroll(new ScrollEvent(new Point(600, 300), 0, -120) { Modifiers = KeyModifiers.Control });
        ui.RunUntilIdle();
        Assert.AreEqual(0, state.ScreenIndex, "and back up");
    }
}
