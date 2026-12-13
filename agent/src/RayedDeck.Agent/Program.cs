using System.Net.Sockets;
using System.Windows.Forms;

namespace RayedDeck.Agent;

/// <summary>
/// ol-DeckAgent — a small home-LAN companion for the Android panel. The
/// server starts first, so a startup failure (the port already in use,
/// above all) is a message box rather than a window that looks alive while
/// nothing is listening. Then the window runs until it is closed, and
/// closing it stops the server cleanly.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        AgentServer server;
        try
        {
            server = new AgentServer(args);
            // No message loop exists yet, so blocking here cannot deadlock.
            server.StartAsync().GetAwaiter().GetResult();
        }
        catch (IOException ex) when (ex.InnerException is SocketException
        { SocketErrorCode: SocketError.AddressAlreadyInUse })
        {
            MessageBox.Show(
                $"Port {AgentServer.Port} is already in use. Is ol-DeckAgent already " +
                "running? Close the other copy and try again.",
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
            Application.Run(new MainForm(server));
            return 0;
        }
        finally
        {
            server.StopAsync().GetAwaiter().GetResult();
        }
    }
}
