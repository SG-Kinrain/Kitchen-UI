using Fuju;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>The pet: dragging it moves its window, clicking it opens and closes the kitchen.</summary>
[TestClass]
public sealed class PetTests
{
    [TestMethod]
    public void DraggingThePetMovesItsWindow()
    {
        var state = new AppState();
        using UITest ui = UITest.Mount(() => new PetView(state), new Size(340, 300));
        ui.RunUntilIdle();

        Node pet = ui.FindByTestId("pet");
        AppWindow window = AppWindow.Of(pet);
        Point before = window.Position;

        ui.Drag(pet, new Point(pet.Bounds.X + pet.Bounds.Width / 2 + 140, pet.Bounds.Y + pet.Bounds.Height / 2 + 60));
        ui.RunUntilIdle();

        Point after = window.Position;
        Assert.AreNotEqual(before, after, "the window followed the drag");
    }

    [TestMethod]
    public void ClickingThePetTogglesTheKitchen()
    {
        var state = new AppState();
        using UITest ui = UITest.Mount(() => new PetView(state), new Size(340, 300));
        ui.RunUntilIdle();

        Assert.IsFalse(state.KitchenOpen);
        ui.Click(ui.FindByTestId("pet"));
        ui.RunUntilIdle();
        Assert.IsTrue(state.KitchenOpen, "one click opens the kitchen");
        ui.Click(ui.FindByTestId("pet"));
        ui.RunUntilIdle();
        Assert.IsFalse(state.KitchenOpen, "another closes it");
    }

    [TestMethod]
    public void ClickingThePetAfterADragStillOpensTheKitchen()
    {
        var state = new AppState();
        using UITest ui = UITest.Mount(() => new PetView(state), new Size(340, 320));
        ui.RunUntilIdle();

        Node pet = ui.FindByTestId("pet");
        ui.Drag(pet, new Point(pet.Bounds.X + pet.Bounds.Width / 2 + 80, pet.Bounds.Y + pet.Bounds.Height / 2 + 40));
        ui.RunUntilIdle();
        Assert.IsFalse(state.KitchenOpen, "a drag should not accidentally open the kitchen");

        ui.Click(pet);
        ui.RunUntilIdle();
        Assert.IsTrue(state.KitchenOpen, "a click right after a drag must open the kitchen");
    }
}
