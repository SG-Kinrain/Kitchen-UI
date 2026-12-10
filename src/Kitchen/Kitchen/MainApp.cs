using Fuju;
using Fuju.Imaging;
using Kitchen.Core;
using Kitchen.Platform;
using Kitchen.Views;
using static Fuju.UI;

namespace Kitchen;

/// <summary>The application: one pet window, and a kitchen window it opens while the curtain is down.</summary>
[Main]
public sealed class MainApp : App
{
    private readonly AppState _state = new(seedMockData: !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO")));
    private TrayIcon? _tray;

    /// <summary>
    /// The tray icon: the application keeps running with its pet on the desktop, and comes back from here.
    /// </summary>
    protected override void OnStarted()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            KitchenLog.Error("UnhandledException", $"IsTerminating={e.IsTerminating}", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            KitchenLog.Error("UnobservedTask", "Unobserved task exception", e.Exception);

        KitchenLog.Info(
            "Startup",
            $"Kitchen started. OS={Environment.OSVersion}, Backend={_state.ActiveBackend}, Project={_state.ProjectDirectory}, WebView2Available={WebView2EnvironmentHost.IsAvailableOnSystem()}");

        _state.UiSync ??= SynchronizationContext.Current;
        _tray = new TrayIcon
        {
            Icon = ImageSource.File("Assets/icon.png"),
            ToolTip = I18n.T("app.name"),
            Menu =
            [
                MenuFlyoutItem(I18n.T("tray.open_kitchen"), () =>
                {
                    _state.OpenKitchen();
                }),
                MenuFlyoutItem(I18n.T("tray.refresh_windows"), () => _state.RefreshDesktopWindows(includeThumbnails: true)),
                MenuFlyoutItem(I18n.T("tray.toggle_theme"), () => ThemeManager.Cycle()),
                MenuFlyoutItem(I18n.T("tray.toggle_lang"), () => I18n.Toggle()),
                MenuFlyoutItem(I18n.T("tray.toggle_engine"), () => _state.ToggleEngine()),
                MenuFlyoutItem(I18n.T("tray.preview_spotlight"), () =>
                {
                    _state.RefreshDesktopWindows(includeThumbnails: false);
                    _state.PreviewSpotlightGuide();
                }),
                MenuFlyoutItem(I18n.T("tray.open_logs"), () =>
                {
                    Directory.CreateDirectory(KitchenLog.LogDirectory);
                    _ = _state.Desktop.TryRevealPath(File.Exists(KitchenLog.LogFilePath) ? KitchenLog.LogFilePath : KitchenLog.LogDirectory);
                }),
                MenuFlyoutSeparator(),
                MenuFlyoutItem(I18n.T("tray.quit"), () =>
                {
                    KitchenLog.Info("Shutdown", "Quit requested from tray");
                    _state.DisposeEngines();
                    App.Current.Quit();
                }),
            ],
            Activated = () =>
            {
                if (_state.KitchenOpen)
                {
                    _state.RequestCloseKitchen();
                    return;
                }
                _state.OpenKitchen();
            },
            KeepsApplicationRunning = true,
        };

        SynchronizationContext? uiSync = SynchronizationContext.Current;
        _ = _state.Desktop.TryRegisterHotkey("Ctrl+Shift+K", () =>
        {
            void Toggle()
            {
                if (_state.KitchenOpen)
                {
                    _state.RequestCloseKitchen();
                    return;
                }
                _state.OpenKitchen();
            }
            if (uiSync is not null)
                uiSync.Post(_ => Toggle(), null);
            else
                Toggle();
        });
    }

    /// <inheritdoc/>
    protected override Window MainWindow()
    {
        I18n.Use(I18n.Culture);
        string demo = Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") ?? string.Empty;
        if (demo.Length == 0)
        {
            _state.RefreshDesktopWindows(includeThumbnails: true);
            _state.RefreshSystemSnapshots(includeClipboard: true);
        }

        if (demo == "2")
        {
            _state.KitchenOpen = true;
            var round = new RoundInfo { Index = 1, Goal = I18n.T("mock.goal.tidy") };
            round.Steps.Add(new StepNode { Id = "s1", Round = 1, Title = I18n.T("step.think"), Detail = "planner", Status = StepStatus.Done });
            round.Steps.Add(new StepNode { Id = "s2", Round = 1, Title = I18n.T("step.scan", 142, 3), Detail = @"D:\assets\brutalist", Status = StepStatus.Done });
            round.Steps.Add(new StepNode { Id = "s3", Round = 1, Title = I18n.T("step.edit", "poster.psd"), Detail = "diff +1 -1", Status = StepStatus.Done });
            round.Steps.Add(new StepNode { Id = "s4", Round = 1, Title = I18n.T("step.drift"), Detail = I18n.T("traffic.yellow"), Status = StepStatus.Blocked, Pacing = TrafficLight.Yellow });
            _state.Rounds.Add(round);
            _state.ScreenIndex = 1;
        }

        if (demo == "3")
            _state.Engine.Start("mock.goal.poster");

        if (demo == "1" || demo == "2")
        {
            _state.KitchenOpen = true;
            _state.RefreshDesktopWindows(includeThumbnails: true);

            // Seed two cards + a read-only reference line for screenshots.
            WindowItem firstWin = _state.Windows[0];
            SnapshotItem linkSnap = _state.Snapshots.FirstOrDefault(s => s.Kind == SnapshotKind.Link) ?? _state.Snapshots[0];
            CountertopCard window = _state.AddCard(CardSource.Window, firstWin.Id, firstWin.Title, firstWin.App, 88, 64, SnapshotKind.Image, firstWin.PreviewImage, firstWin.AspectRatio);
            CountertopCard poster = _state.AddCard(CardSource.Snapshot, linkSnap.Id, linkSnap.Title, I18n.T("kind." + linkSnap.Kind.ToString().ToLowerInvariant()), 480, 210, linkSnap.Kind, linkSnap.PreviewImage, 1.55f, linkSnap.Body);
            _state.AddEdge(window.Id, poster.Id, VerbKind.Reference);
        }

        (float petX, float petY) = _state.Desktop.GetPrimaryWorkAreaCorner(Tokens.PetWindowWidth, Tokens.PetWindowHeight, margin: 16f);
        return new Window(I18n.T("app.name"), new Size(Tokens.PetWindowWidth, Tokens.PetWindowHeight), () => new PetView(_state))
        {
            Backdrop = Backdrop.Transparent,
            Background = Color.Transparent,
            AlwaysOnTop = true,
            ShowInactive = true,
            TitleBar = TitleBarStyle.Custom,
            MinSize = new Size(Tokens.PetWindowWidth, Tokens.PetWindowHeight),
            MaxSize = new Size(Tokens.PetWindowWidth, Tokens.PetWindowHeight),
            Position = new Point(petX, petY),
            PlacementKey = "pet",
        };
    }
}
