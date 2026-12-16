using Microsoft.UI.Xaml;

namespace RayedDeck.Agent;

/// <summary>
/// The WinUI application, and as little of it as there can be: the
/// Fluent resources App.xaml merged, an explicit shutdown, and a hand
/// on to <see cref="Program"/>, which had already claimed the single
/// instance and started the server before any of this existed.
///
/// Explicit shutdown, because a tray start shows no window at all and
/// closing the window only hides it: Quit is the one thing that ends
/// the loop, and it says so itself through
/// <see cref="Program.ExitApplication"/>.
/// </summary>
public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        // A window bug is logged and said plainly rather than taking
        // the server down with it; see Program for the bounds.
        UnhandledException += (_, e) => Program.ReportUiException(e);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args) => Program.Launch();
}
