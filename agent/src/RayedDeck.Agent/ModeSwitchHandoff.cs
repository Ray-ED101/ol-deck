using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The two halves of a mode switch that touch Windows: starting the
/// other executable, and the successor waiting its turn. The rules
/// — which file, where it lives, the marker it carries — are Core's
/// (<see cref="ModeSwitchRules"/>).
///
/// Nothing here elevates anything itself. To Admin, the Admin
/// executable is started through the shell and its own
/// requireAdministrator manifest is what asks, exactly as a
/// double-click would; a declined prompt comes back as
/// ERROR_CANCELLED while the current agent is still serving, so the
/// caller simply does not quit. Back to Non-admin, the ordinary
/// executable goes with the person's non-elevated token and no
/// other route, because a direct start from the admin agent would
/// hand it administrator rights. The successor is started before
/// the current copy quits and waits for the single-instance claim,
/// which the current copy releases only after its server has
/// stopped, so the two never fight over the port or the layouts and
/// there is no gap in which a person has to find a file.
/// </summary>
internal static class ModeSwitchHandoff
{
    /// <summary>How a successor start went. <see cref="Error"/> is
    /// the native code where Windows gave one, for the log and the
    /// dialog; never a path.</summary>
    internal sealed record Launch(bool Started, bool Cancelled, int? Error);

    /// <summary>Longer than the bounded server stop by a wide
    /// margin, and still a bound: a predecessor that never releases
    /// the claim leaves the successor saying so rather than waiting
    /// headless for ever.</summary>
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan PortTimeout = TimeSpan.FromSeconds(5);

    public static Launch StartSuccessor(string target, bool currentlyAdmin)
    {
        var argument = ModeSwitchRules.Argument(Environment.ProcessId);
        var directory = Path.GetDirectoryName(target) ?? string.Empty;
        if (currentlyAdmin)
        {
            var (processId, error) =
                Elevation.StartWithoutAdminRights(target, argument, directory);
            return new Launch(processId is not null, Cancelled: false,
                processId is null ? error : null);
        }

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = target,
                // Through the shell, so the executable's manifest is
                // honoured and Windows shows its own administrator
                // prompt; a direct CreateProcess of a
                // requireAdministrator file is only refused.
                UseShellExecute = true,
                WorkingDirectory = directory,
            };
            start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            // The shell can answer without a process for a file it
            // routed elsewhere; an executable it really started has
            // one, and anything else is not a switch to quit for.
            return new Launch(process is not null, Cancelled: false, Error: null);
        }
        catch (Win32Exception ex)
        {
            return new Launch(false,
                ModeSwitchRules.WasCancelled(ex.NativeErrorCode), ex.NativeErrorCode);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return new Launch(false, Cancelled: false, Error: null);
        }
    }

    /// <summary>The single-instance claim, waited for: the copy being
    /// replaced holds it until its server has stopped and it has
    /// gone. Each attempt lets go of any handle it opened, so waiting
    /// never keeps the predecessor's mutex alive past the predecessor
    /// — and an elevated predecessor's mutex, which this process may
    /// not open at all, reads as held until it is gone, which is the
    /// answer wanted. Null past the bound.</summary>
    public static SingleInstance? TryAcquireAfterPredecessor()
    {
        var deadline = DateTimeOffset.UtcNow + ClaimTimeout;
        while (true)
        {
            if (SingleInstance.TryAcquire() is { } instance)
            {
                return instance;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                return null;
            }

            Thread.Sleep(100);
        }
    }

    /// <summary>The port, given a moment to be really free. The claim
    /// is released after the server stops in the ordinary quit, but a
    /// stop that overran its bound exits the process with the socket
    /// closing behind it, and a successor that bound in that sliver
    /// would report the port in use by nobody. Asked of the system's
    /// listener table rather than by binding a probe of our own, and
    /// only waited for: a port some other program holds is the
    /// startup error's to name, exactly as on an ordinary launch.</summary>
    public static void WaitForPortFree(int port)
    {
        var deadline = DateTimeOffset.UtcNow + PortTimeout;
        while (DateTimeOffset.UtcNow < deadline && Listening(port))
        {
            Thread.Sleep(100);
        }
    }

    private static bool Listening(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners().Any(end => end.Port == port);
        }
        catch (NetworkInformationException)
        {
            // The table would not answer; the bind itself will.
            return false;
        }
    }
}
