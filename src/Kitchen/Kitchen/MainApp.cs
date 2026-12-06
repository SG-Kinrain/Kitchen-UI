using Fuju;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen;

/// <summary>The application: one pet window, and a kitchen window it opens while the curtain is down.</summary>
[Main]
public sealed class MainApp : App
{
    private readonly AppState _state = new();

    /// <inheritdoc/>
    protected override Window MainWindow()
    {
        I18n.Use(I18n.Culture);
        if (Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") == "1")
            _state.KitchenOpen = true;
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
