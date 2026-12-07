using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

public sealed partial class KitchenView
{
    private async Task InitializeAndEnterAsync()
    {
        bool reducesMotion = WindowHost?.Clock.ReducesMotion == true;
        if (AppWindow.Of(this) is { } window)
        {
            nint handle = window.NativeHandle;
            for (int i = 0; i < 100 && handle == 0 && !Unmounted.IsCancellationRequested; i++)
            {
                await Task.Delay(4, Unmounted);
                handle = window.NativeHandle;
            }

            if (handle != 0)
            {
                _state.KitchenHandle = handle;
                Func<Task> exitHandler = () =>
                {
                    window.Post(() => _ = ExitAndCloseAsync());
                    return Task.CompletedTask;
                };
                _state.KitchenExitRequested = exitHandler;
                Unmounted.Register(() =>
                {
                    if (_state.KitchenHandle == handle) _state.KitchenHandle = 0;
                    if (_state.KitchenExitRequested == exitHandler) _state.KitchenExitRequested = null;
                });
                ConfigureOverlayWindow(handle);
                window.Show();
                window.Activate();
                EnsurePetOnTop();
            }

            if (reducesMotion)
            {
                SnapEntranceFinal();
                return;
            }

            if (handle != 0)
                _ = FlyForegroundAsync(handle);
            else
                ForegroundArrived = true;

            await EnterAsync();
            return;
        }

        ForegroundArrived = true;
        if (reducesMotion)
            SnapEntranceFinal();
        else
            await EnterAsync();
    }

    private void SnapEntranceFinal()
    {
        _curtainAlpha.SnapTo(1f);
        _topBarAlpha.SnapTo(1f);
        _topBarSlide.SnapTo(0f);
        _railAlpha.SnapTo(1f);
        _railSlide.SnapTo(0f);
        _centerAlpha.SnapTo(1f);
        _centerSlide.SnapTo(0f);
        _centerScale.SnapTo(1f);
        _trayAlpha.SnapTo(1f);
        _traySlide.SnapTo(0f);
        ForegroundArrived = true;
    }

    private async Task EnterAsync()
    {
        if (_exiting)
            return;
        _ = _curtainAlpha.AnimateTo(1f, Motion.Milliseconds(260, MotionKit.Enter));
        _ = _topBarAlpha.AnimateTo(1f, Motion.Milliseconds(220, MotionKit.Enter));
        _ = _topBarSlide.AnimateTo(0f, Motion.Milliseconds(240, MotionKit.Enter));
        await Task.Delay(40, Unmounted);
        if (_exiting)
            return;
        _ = _railAlpha.AnimateTo(1f, Motion.Milliseconds(220, MotionKit.Enter));
        _ = _railSlide.AnimateTo(0f, Motion.Milliseconds(260, MotionKit.Enter));
        await Task.Delay(30, Unmounted);
        if (_exiting)
            return;
        _ = _centerAlpha.AnimateTo(1f, Motion.Milliseconds(240, MotionKit.Enter));
        _ = _centerSlide.AnimateTo(0f, Motion.Milliseconds(260, MotionKit.Enter));
        _ = _centerScale.AnimateTo(1f, Motion.Milliseconds(260, MotionKit.Enter));
        await Task.Delay(30, Unmounted);
        if (_exiting)
            return;
        _ = _trayAlpha.AnimateTo(1f, Motion.Milliseconds(240, MotionKit.Enter));
        await _traySlide.AnimateTo(0f, Motion.Milliseconds(300, MotionKit.Enter));
    }

    internal async Task ExitAndCloseAsync()
    {
        if (_exiting)
            return;
        _exiting = true;

        if (WindowHost?.Clock.ReducesMotion != true)
            await ExitAsync();

        if (Unmounted.IsCancellationRequested)
            return;

        AppWindow.Of(this)?.Hide();
        _state.KitchenOpen = false;
    }

    internal async Task ExitAsync()
    {
        _exiting = true;
        Motion leave = Motion.Milliseconds(200, MotionKit.Exit);
        Motion curtainLeave = Motion.Milliseconds(220, MotionKit.Exit);
        Task? flightTask = TryStartReturnFlightAsync();

        Task tray = Task.WhenAll(
            _trayAlpha.AnimateTo(0f, leave),
            _traySlide.AnimateTo(Tokens.TrayHeight + 44f, leave));
        Task rail = Task.WhenAll(
            _railAlpha.AnimateTo(0f, leave),
            _railSlide.AnimateTo(-(Tokens.RailWidth + 36f), leave));
        Task center = Task.WhenAll(
            _centerAlpha.AnimateTo(0f, leave),
            _centerSlide.AnimateTo(18f, leave),
            _centerScale.AnimateTo(0.96f, leave));
        Task top = Task.WhenAll(
            _topBarAlpha.AnimateTo(0f, leave),
            _topBarSlide.AnimateTo(-28f, leave));
        Task curtain = _curtainAlpha.AnimateTo(0f, curtainLeave);

        if (flightTask is not null)
            await Task.WhenAll(tray, rail, center, top, curtain, flightTask);
        else
            await Task.WhenAll(tray, rail, center, top, curtain);

        ForegroundFlight = null;
    }

    private Task? TryStartReturnFlightAsync()
    {
        if (AppWindow.Of(this)?.NativeHandle is not { } handle || handle == 0
            || _foregroundTile is not { } tile || tile.BoundsInWindow is not { Width: > 0, Height: > 0 } fromTile
            || _state.Windows.FirstOrDefault(w => w.WasActive) is not { Handle: not 0, PreviewImage: { } image } active
            || !_state.Desktop.TryGetWindowRect(active.Handle, out int left, out int top, out int right, out int bottom)
            || !_state.Desktop.TryGetWindowRect(handle, out int originX, out int originY, out _, out _)
            || right <= left || bottom <= top)
            return null;

        float scale = _state.Desktop.GetWindowScale(handle);
        var dest = new Rect((left - originX) / scale, (top - originY) / scale, (right - left) / scale, (bottom - top) / scale);
        ForegroundArrived = false;
        _windowTravel.SnapTo(0f);
        ForegroundFlight = new WindowFlight(image, fromTile, dest, 6f, 0f);
        return _windowTravel.AnimateTo(1f, Motion.Milliseconds(200, MotionKit.Exit));
    }

    private void EnsurePetOnTop()
    {
        if (_state.PetHandle != 0 && _state.KitchenHandle != 0)
            _state.Desktop.TryEnsureWindowAbove(_state.PetHandle, _state.KitchenHandle);
    }

    private async Task FlyForegroundAsync(nint handle)
    {
        if (_state.Windows.FirstOrDefault(w => w.WasActive) is not { Handle: not 0, PreviewImage: { } image } active
            || !_state.Desktop.TryGetWindowRect(active.Handle, out int left, out int top, out int right, out int bottom)
            || !_state.Desktop.TryGetWindowRect(handle, out int originX, out int originY, out _, out _))
        {
            ForegroundArrived = true;
            return;
        }

        Rect target = default;
        for (int i = 0; i < 25 && !Unmounted.IsCancellationRequested; i++)
        {
            if (_foregroundTile is { } tile && tile.BoundsInWindow is { Width: > 0, Height: > 0 } b)
            {
                target = b;
                break;
            }
            await Task.Delay(8, Unmounted);
        }

        if (_exiting)
            return;
        if (target.Width <= 0 || target.Height <= 0 || right <= left || bottom <= top)
        {
            ForegroundArrived = true;
            return;
        }

        float scale = _state.Desktop.GetWindowScale(handle);
        _windowTravel.SnapTo(0f);
        ForegroundFlight = new WindowFlight(image,
            new Rect((left - originX) / scale, (top - originY) / scale, (right - left) / scale, (bottom - top) / scale), target, 0f, 6f);
        await _windowTravel.AnimateTo(1f, Motion.Milliseconds(300, MotionKit.Travel));
        if (_exiting)
            return;
        ForegroundArrived = true;
        ForegroundFlight = null;
    }

    private Node ForegroundFlightLayer()
    {
        if (ForegroundFlight is not { } flight)
            return Stack();

        Rect a = flight.From;
        Rect b = flight.To;
        return Absolute(
            Stack(Image(flight.Image).Stretch(Stretch.Uniform).Grow())
                .Width(() => float.Lerp(a.Width, b.Width, _windowTravel.Value))
                .Height(() => float.Lerp(a.Height, b.Height, _windowTravel.Value))
                .CornerRadius(() => float.Lerp(flight.RadiusFrom, flight.RadiusTo, _windowTravel.Value))
                .Border(1, Tokens.Accent.WithAlpha(0.75f))
                .Elevation(FluentElevation.Flyout)
                .Clip()
                .Style(() => new Style().Translate(float.Lerp(a.X, b.X, _windowTravel.Value),
                    float.Lerp(a.Y, b.Y, _windowTravel.Value)))
                .At(0, 0));
    }

    private void RefreshBlur()
    {
        if (AppWindow.Of(this)?.NativeHandle is { } handle && handle != 0)
        {
            ConfigureOverlayWindow(handle);
            EnsurePetOnTop();
        }
    }

    private void ConfigureOverlayWindow(nint handle)
    {
        _state.Desktop.TryDisableWindowTransitions(handle);
        _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: false);
        _ = _state.Desktop.TryEnableBlur(handle, Tokens.BlurTintAbgr);
    }

    private async Task SwitchScreenAsync(int next)
    {
        _targetScreen = next;
        if (WindowHost?.Clock.ReducesMotion == true)
        {
            DisplayedScreen = next;
            _screenSlide.SnapTo(0f);
            _screenScale.SnapTo(1f);
            _screenAlpha.SnapTo(1f);
            return;
        }

        int dir = next > DisplayedScreen ? 1 : -1;
        Motion leave = Motion.Milliseconds(120, MotionKit.Exit);
        _ = _screenAlpha.AnimateTo(0f, leave);
        _ = _screenScale.AnimateTo(0.98f, leave);
        await _screenSlide.AnimateTo(-dir * 32f, leave);

        if (_targetScreen != next || Unmounted.IsCancellationRequested)
            return;

        DisplayedScreen = next;
        _screenSlide.SnapTo(dir * 36f);
        _screenScale.SnapTo(0.98f);
        _screenAlpha.SnapTo(0f);

        Motion enter = Motion.Milliseconds(210, MotionKit.Enter);
        _ = _screenAlpha.AnimateTo(1f, enter);
        _ = _screenScale.AnimateTo(1f, enter);
        await _screenSlide.AnimateTo(0f, enter);
    }

}
