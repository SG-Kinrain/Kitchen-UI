using Fuju.Graphics;
using Fuju;
using Fuju.Animation;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The pet: a small breathing body with a traffic-light ring, a bubble that says what the run is doing, and a
/// click that brings the kitchen down.
/// </summary>
public sealed partial class PetView : Component
{
    private readonly AppState _state;
    private readonly Animated<float> _breath;
    private bool _dragged;
    private Point _dragStart;

    public PetView(AppState state)
    {
        _state = state;
        _breath = Animated.Create(1f);
    }

    protected override Node Build()
    {
        _ = BreatheAsync();
        return Absolute(
                Show(() => _state.Bubble.Length > 0, Bubble).At(38, 6),
                Canvas(DrawPet)
                    .Width(148)
                    .Height(148)
                    .At(96, 146)
                    .TestId("pet")
                    .Draggable(OnDrag, threshold: 8)
                    .OnPointerReleased(_ =>
                    {
                        if (_dragged)
                            return;
                        _state.KitchenOpen = !_state.KitchenOpen;
                    })
                    .ToolTip(I18n.T("pets.kitchen")),
                KitchenWindow())
            .Width(340)
            .Height(300);
    }

    private Node Bubble()
    {
        Color tint = _state.Traffic switch
        {
            TrafficLight.Yellow => Tokens.Yellow,
            TrafficLight.Red => Tokens.Red,
            _ => Tokens.Stroke,
        };

        var bubble = Column(
                Text(() => _state.Bubble).FontSize(12).Foreground(Tokens.Ink).Wrap().MaxLines(4),
                Show(() => _state.Running, () => Row(
                        W.Pill(I18n.T("pet.stop"), false, () => _state.Engine.Abort()),
                        W.Pill(I18n.T("pet.steer"), false, () => _state.Engine.Steer(I18n.T("pet.steer"))))
                    .Gap(6)))
            .Padding(12)
            .CornerRadius(14)
            .Background(Tokens.Panel)
            .Border(1, tint)
            .Width(248);

        return Stack(bubble).Width(264);
    }

    private Node KitchenWindow() =>
        ShowWindow(
            () => _state.KitchenOpen,
            new Window(I18n.T("kitchen.title"), new Size(1280, 820), () => new KitchenView(_state))
            {
                Backdrop = Backdrop.Transparent,
                Background = Color.Transparent,
                TitleBar = TitleBarStyle.Custom,

                // The kitchen is a layer over the desktop, not a window in the middle of it.
                State = WindowState.Maximized,
                PlacementKey = "kitchen",
            },
            closed: () => _state.KitchenOpen = false);

    private void OnDrag(DragEventArgs e)
    {
        AppWindow? window = AppWindow.Of(this);
        if (window is null)
            return;

        switch (e.Phase)
        {
            case DragPhase.Started:
                _dragged = false;
                _dragStart = window.Position;
                break;
            case DragPhase.Moved:
                _dragged = true;
                window.Position = new Point(_dragStart.X + e.Total.X, _dragStart.Y + e.Total.Y);
                break;
        }
    }

    private void DrawPet(CanvasContext canvas)
    {
        Size size = canvas.Size;
        float cx = size.Width / 2f;
        float cy = size.Height / 2f;
        float scale = _breath.Value;
        float radius = 42f * scale;

        // A soft shadow so the body sits on the desktop rather than floating.
        canvas.FillCircle(new Point(cx, cy + 38), radius * 0.86f, Color.Argb(0x33000000));

        // The traffic-light ring, drawn before the body so it reads as a halo.
        TrafficLight light = _state.Traffic;
        if (light != TrafficLight.Green)
        {
            Color ring = light == TrafficLight.Yellow ? Tokens.Yellow : Tokens.Red;
            var path = canvas.NewPath();
            float sweep = light == TrafficLight.Yellow ? 360f * Math.Clamp(_state.YellowProgress, 0f, 1f) : 360f;
            path.AddArc(new Point(cx, cy), radius + 9f, -90f, sweep);
            canvas.StrokePath(path, ring, 3.5f, StrokeJoin.Round, StrokeCap.Round);
        }

        canvas.FillCircle(new Point(cx, cy), radius, Tokens.PetBody);
        canvas.FillCircle(new Point(cx, cy - radius * 0.12f), radius * 0.82f, Color.Argb(0x18FFFFFF));

        // Eyes: two dots, and a small mouth that opens while a run is in flight.
        float eyeY = cy - radius * 0.16f;
        canvas.FillCircle(new Point(cx - radius * 0.30f, eyeY), 3.6f * scale, Tokens.Ink);
        canvas.FillCircle(new Point(cx + radius * 0.30f, eyeY), 3.6f * scale, Tokens.Ink);

        var mouth = canvas.NewPath();
        if (_state.Running)
            mouth.AddArc(new Point(cx, cy + radius * 0.18f), 5.5f * scale, 0f, 360f);
        else
            mouth.AddArc(new Point(cx, cy + radius * 0.22f), 7f * scale, 20f, 140f);
        canvas.StrokePath(mouth, Tokens.Ink, 2.4f, StrokeJoin.Round, StrokeCap.Round);
    }

    /// <summary>Breathes forever, with a spring, so the pet is alive even when nothing runs.</summary>
    private async Task BreatheAsync()
    {
        while (!Unmounted.IsCancellationRequested)
        {
            await _breath.AnimateTo(1.05f, MotionKit.Settle);
            await _breath.AnimateTo(1f, MotionKit.Settle);
        }
    }
}


