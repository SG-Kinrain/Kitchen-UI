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
    public void ACardCanBeDraggedTwiceWithoutDrifting()
    {
        var state = new AppState();
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("snap-" + state.Snapshots[0].Id));
        ui.RunUntilIdle();
        Node card = ui.FindByTestId("card-" + state.Cards[0].Id);
        float x0 = state.Cards[0].X;
        float y0 = state.Cards[0].Y;

        ui.Drag(card, new Point(card.BoundsInWindow.X + card.BoundsInWindow.Width / 2 + 120, card.BoundsInWindow.Y + card.BoundsInWindow.Height / 2 + 60));
        ui.RunUntilIdle();
        float x1 = state.Cards[0].X;
        float y1 = state.Cards[0].Y;
        Assert.IsTrue(x1 > x0 + 60, "first drag moved right");
        Assert.IsTrue(y1 > y0 + 30, "first drag moved down");

        // Second drag from the new position must move cleanly relative to x1/y1, never snapping back.
        card = ui.FindByTestId("card-" + state.Cards[0].Id);
        ui.Drag(card, new Point(card.BoundsInWindow.X + card.BoundsInWindow.Width / 2 + 90, card.BoundsInWindow.Y + card.BoundsInWindow.Height / 2 + 40));
        ui.RunUntilIdle();
        Assert.IsTrue(state.Cards[0].X > x1 + 40, "second drag continued smoothly right");
        Assert.IsTrue(state.Cards[0].Y > y1 + 15, "second drag continued smoothly down");
    }

    [TestMethod]
    public void DraggingFromEdgePortOpensInlineVerbPopoverAndLinksCards()
    {
        var state = new AppState();
        CountertopCard a = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "Card A", "text", 60, 80, SnapshotKind.Text);
        CountertopCard b = state.AddCard(CardSource.Snapshot, state.Snapshots[1].Id, "Card B", "image", 380, 120, SnapshotKind.Image);

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();
        state.CountertopBoundsInWindow = new Rect(98, 180, 1160, 400);

        // Simulate dragging wire from card A's port onto card B.
        state.BeginWire(a, 240, 150);
        state.UpdateWire(420, 160);
        Assert.AreEqual(b.Id, state.WiringHoverCardId, "card B magnetizes under wire tip");
        state.EndWire(420, 160);
        ui.RunUntilIdle();

        Assert.IsNotNull(state.PendingVerbPopover, "midpoint verb popover opens on release");
        ui.Click(ui.FindByTestId("inline-verb-reference"));
        ui.RunUntilIdle();

        Assert.IsNull(state.PendingVerbPopover, "popover closes after picking verb");
        Assert.AreEqual(1, state.Edges.Count, "one edge created");
        Assert.AreEqual(VerbKind.Reference, state.Edges[0].Verb);
    }

    [TestMethod]
    public void DraggingSnapshotOntoCountertopLandsAtDropCoordinate()
    {
        var state = new AppState();
        state.CountertopBoundsInWindow = new Rect(100, 180, 1100, 420);
        SnapshotItem snap = state.Snapshots[0];
        var payload = new DragPayload(CardSource.Snapshot, snap.Id, snap.Title, "img", snap.Kind, 1.55f, null, snap.Body);

        state.BeginExternalDrag(payload, new Point(150, 720));
        state.UpdateExternalDrag(new Point(640, 380));
        bool dropped = state.EndExternalDrag(new Point(640, 380));

        Assert.IsTrue(dropped, "drop inside countertop succeeds");
        Assert.AreEqual(1, state.Cards.Count);
        Assert.IsTrue(state.Cards[0].X > 350 && state.Cards[0].X < 550, "landed near drop X");
        Assert.IsTrue(state.Cards[0].Y > 80 && state.Cards[0].Y < 200, "landed near drop Y");
    }

    [TestMethod]
    public void ThemeManagerSwitchesBetweenWin11LightDarkAndLiquidGlass()
    {
        KitchenThemeId orig = ThemeManager.CurrentId;
        try
        {
            ThemeManager.Use(KitchenThemeId.Win11Light);
            Assert.AreEqual(Fuju.Theming.ThemeVariant.Light, Tokens.Variant);
            ThemeManager.Cycle();
            Assert.AreEqual(KitchenThemeId.Win11Dark, ThemeManager.CurrentId);
            Assert.AreEqual(Fuju.Theming.ThemeVariant.Dark, Tokens.Variant);
            ThemeManager.Cycle();
            Assert.AreEqual(KitchenThemeId.LiquidGlass, ThemeManager.CurrentId);
        }
        finally
        {
            ThemeManager.Use(orig);
        }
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

    [TestMethod]
    public void SourceCardRemainsDraggableAndEditableAfterLinking()
    {
        var state = new AppState();
        CountertopCard a = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "Card A", "text", 60, 80, SnapshotKind.Text);
        CountertopCard b = state.AddCard(CardSource.Snapshot, state.Snapshots[1].Id, "Card B", "image", 380, 120, SnapshotKind.Image);
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("verb-read"));
        ui.Click(ui.FindByTestId("card-" + a.Id));
        ui.Click(ui.FindByTestId("card-" + b.Id));
        ui.RunUntilIdle();
        Assert.AreEqual(1, state.Edges.Count);

        Node cardA = ui.FindByTestId("card-" + a.Id);
        float ax0 = a.X;
        ui.Drag(cardA, new Point(cardA.BoundsInWindow.X + cardA.BoundsInWindow.Width / 2 + 80, cardA.BoundsInWindow.Y + cardA.BoundsInWindow.Height / 2 + 40));
        ui.RunUntilIdle();
        Assert.IsTrue(a.X > ax0 + 30, $"source card A must remain draggable after edge link (x0={ax0}, x={a.X})");

        Node noteA = ui.FindByTestId("note-" + a.Id);
        ui.Click(noteA);
        ui.Type("after link");
        ui.RunUntilIdle();
        Assert.AreEqual("after link", a.Note);
    }

    [TestMethod]
    public void LinkedCardsRemainOperableDuringPopoverAndAfterReopeningPostFire()
    {
        var state = new AppState() { KitchenOpen = true };
        CountertopCard a = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "Card A", "text", 60, 80, SnapshotKind.Text);
        CountertopCard b = state.AddCard(CardSource.Snapshot, state.Snapshots[1].Id, "Card B", "image", 380, 120, SnapshotKind.Image);
        CountertopCard c = state.AddCard(CardSource.Snapshot, state.Snapshots[2].Id, "Card C", "link", 680, 140, SnapshotKind.Link);

        using (UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820)))
        {
            ui.RunUntilIdle();
            state.CountertopBoundsInWindow = new Rect(98, 180, 1160, 400);

            // Open the inline verb popover between A and B.
            state.BeginWire(a, 240, 150);
            state.UpdateWire(420, 160);
            state.EndWire(420, 160);
            ui.RunUntilIdle();
            Assert.IsNotNull(state.PendingVerbPopover);

            // Even while the inline popover is open, upstream card A outside the popover must stay draggable.
            Node cardA = ui.FindByTestId("card-" + a.Id);
            float ax0 = a.X;
            ui.Drag(cardA, new Point(cardA.BoundsInWindow.X + cardA.BoundsInWindow.Width / 2 + 24, cardA.BoundsInWindow.Y + cardA.BoundsInWindow.Height / 2 + 12));
            ui.RunUntilIdle();
            Assert.IsTrue(a.X > ax0 + 10, "upstream card A must stay draggable while popover is open");

            // Commit the edge and verify edge badge + both cards remain interactive, and port-A can still wire to C.
            ui.Click(ui.FindByTestId("inline-verb-reference"));
            ui.RunUntilIdle();
            Assert.AreEqual(1, state.Edges.Count);
            Assert.IsNotNull(ui.FindByTestId("edge-" + state.Edges[0].Id));

            Node portA = ui.FindByTestId("port-" + a.Id);
            Node cardC = ui.FindByTestId("card-" + c.Id);
            ui.Drag(portA, new Point(cardC.BoundsInWindow.X + cardC.BoundsInWindow.Width / 2, cardC.BoundsInWindow.Y + cardC.BoundsInWindow.Height / 2));
            ui.RunUntilIdle();
            Assert.IsNotNull(state.PendingVerbPopover, "source card wire port must remain draggable after linking");
            ui.Click(ui.FindByTestId("inline-verb-read"));
            ui.RunUntilIdle();
            Assert.AreEqual(2, state.Edges.Count);

            // Fire the round, then reopen the kitchen with the linked cards still on the countertop.
            ui.Click(ui.FindByTestId("fire"));
            Assert.IsTrue(state.Firing, "countertop should enter firing state");
            Assert.IsTrue(state.Running, "round should start immediately on fire");
        }

        state.Firing = false;
        state.KitchenOpen = false;

        // Reopen kitchen with the linked cards still on the countertop; upstream card A must still drag & edit cleanly.
        state.KitchenOpen = true;
        using (UITest ui2 = UITest.Mount(() => new KitchenView(state), new Size(1280, 820)))
        {
            ui2.RunUntilIdle();

            Node cardA = ui2.FindByTestId("card-" + a.Id);
            float axBefore = a.X;
            ui2.Drag(cardA, new Point(cardA.BoundsInWindow.X + cardA.BoundsInWindow.Width / 2 + 60, cardA.BoundsInWindow.Y + cardA.BoundsInWindow.Height / 2 + 20));
            ui2.RunUntilIdle();
            Assert.IsTrue(a.X > axBefore + 25, $"upstream card A must stay draggable after reopening post-fire (before={axBefore}, after={a.X})");

            Node noteA = ui2.FindByTestId("note-" + a.Id);
            ui2.Click(noteA);
            ui2.Type("post-fire edit");
            ui2.RunUntilIdle();
            Assert.AreEqual("post-fire edit", a.Note);

            // Clicking the edge badge still removes the edge.
            string firstEdgeId = state.Edges[0].Id;
            ui2.Click(ui2.FindByTestId("edge-" + firstEdgeId));
            ui2.RunUntilIdle();
            Assert.AreEqual(1, state.Edges.Count);
        }
    }
}
