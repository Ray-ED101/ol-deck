using System.Net.Sockets;
using System.Windows.Forms;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// ol-DeckAgent — a small home-LAN companion for the Android panel.
///
/// One copy per signed-in session, claimed before anything else starts: a
/// second launch asks the running copy to show its window and exits, and a
/// <c>--tray</c> second launch (auto-start) exits quietly. Then the server
/// starts, so a startup failure (the port already in use, above all) is a
/// message box rather than a window that looks alive while nothing is
/// listening. The window runs until Quit; closing it only hides it to the
/// system tray, and <c>--tray</c> starts it hidden there.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var startInTray = StartupCommand.StartsInTray(args);
        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            if (!startInTray)
            {
                SingleInstance.SignalExisting();
            }

            return 0;
        }

        AgentServer server;
        try
        {
            server = new AgentServer(StartupCommand.WithoutTrayArgument(args));
            // No message loop exists yet, so blocking here cannot deadlock.
            server.StartAsync().GetAwaiter().GetResult();
        }
        catch (IOException ex) when (ex.InnerException is SocketException
        { SocketErrorCode: SocketError.AddressAlreadyInUse })
        {
            // A second copy in this session never gets this far, so the port
            // is held by another program, or an agent in another session.
            MessageBox.Show(
                $"Port {AgentServer.Port} is already in use by another program, " +
                "so ol-DeckAgent cannot serve the phone. Close whatever is " +
                "using the port and try again.",
                "ol-DeckAgent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"ol-DeckAgent could not start.\n\n{ex.Message}",
                "ol-DeckAgent", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        try
        {
            using var form = new MainForm(server, startInTray);
            instance.ListenForShowRequests(form.ShowWindow);
            Application.Run(form);
            return 0;
        }
        finally
        {
            server.StopAsync().GetAwaiter().GetResult();
        }
    }
}
