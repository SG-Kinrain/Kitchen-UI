using Fuju;
using Fuju.Imaging;
using Kitchen.Core;
using Kitchen.Views;
using static Fuju.UI;

namespace Kitchen;

/// <summary>The application: one pet window, and a kitchen window it opens while the curtain is down.</summary>
[Main]
public sealed class MainApp : App
{
    private readonly AppState _state = new();
    private TrayIcon? _tray;

    /// <summary>
    /// The tray icon: the application keeps running with its pet on the desktop, and comes back from here.
    /// </summary>
    protected override void OnStarted()
    {
        _tray = new TrayIcon
        {
            Icon = ImageSource.File("Assets/icon.png"),
            ToolTip = I18n.T("app.name"),
            Menu =
            [
                MenuFlyoutItem(I18n.T("tray.open_kitchen"), () => _state.KitchenOpen = true),
                MenuFlyoutSeparator(),
                MenuFlyoutItem(I18n.T("tray.quit"), () => App.Current.Quit()),
            ],
            Activated = () => _state.KitchenOpen = true,
            KeepsApplicationRunning = true,
        };
    }

    /// <inheritdoc/>
    protected override Window MainWindow()
    {
        I18n.Use(I18n.Culture);
        string demo = Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") ?? string.Empty;
        if (demo == "2")
        {
            _state.KitchenOpen = true;
            var round = new RoundInfo { Index = 1, Goal = I18n.T("mock.goal.tidy") };
            round.Steps.Add(new StepNode { Id = "s1", Round = 1, Title = "Thought about it", Detail = "planner", Status = StepStatus.Done });
            round.Steps.Add(new StepNode { Id = "s2", Round = 1, Title = "Scanned 142 folders, 3 hits", Detail = @"D:\assets\brutalist", Status = StepStatus.Done });
            round.Steps.Add(new StepNode { Id = "s3", Round = 1, Title = "Edited poster.psd", Detail = "diff +1 -1", Status = StepStatus.Done });
            round.Steps.Add(new StepNode { Id = "s4", Round = 1, Title = "Drifting", Detail = "scope-drift", Status = StepStatus.Blocked, Pacing = TrafficLight.Yellow });
            _state.Rounds.Add(round);
            _state.ScreenIndex = 1;
        }

        if (demo == "3")
            _state.Engine.Start("mock.goal.poster");

        if (demo == "1" || demo == "2")
        {
            _state.KitchenOpen = true;

            // A demo state for screenshots: two cards and a read line between them.
            CountertopCard window = _state.AddCard(CardSource.Window, "win-1", "Brutalist_Textures", "Explorer", 72, 56, SnapshotKind.Image);
            CountertopCard poster = _state.AddCard(CardSource.Snapshot, _state.Snapshots[2].Id, "Reference board", "link", 480, 264, SnapshotKind.Link);
            _state.AddEdge(window.Id, poster.Id, VerbKind.Reference);
        }
        return new Window(I18n.T("app.name"), new Size(340, 300), () => new PetView(_state))
        {
            Backdrop = Backdrop.Transparent,
            Background = Color.Transparent,
            AlwaysOnTop = true,
            ShowInactive = true,
            TitleBar = TitleBarStyle.Custom,
            MinSize = new Size(340, 300),
            MaxSize = new Size(340, 300),
            Position = new Point(1500, 820),
            PlacementKey = "pet",
        };
    }
}
