using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Which mode this process really is, and how the admin one opens an
/// ordinary program without lending it administrator rights.
///
/// The mode is the token's, never the file name's. An ordinary
/// executable from the admin agent is started with the interactive
/// person's own non-elevated token — the linked limited token UAC
/// minted beside this one where there is one, and otherwise the
/// shell's token in this same session, which is that same person at
/// medium integrity — through the documented
/// CreateProcessWithTokenW, with that token's environment and the
/// interactive desktop. WTSQueryUserToken is not a route here: it
/// needs the LocalSystem context, which an elevated desktop agent
/// is not and should not become. Where Windows answers
/// ERROR_ELEVATION_REQUIRED the program's own manifest is demanding
/// rights this agent holds, and that one program goes elevated;
/// any other de-elevation failure refuses whole, because an
/// ordinary program must never receive administrator rights as a
/// fallback for a token call that failed. A Windows scheme the
/// shell routes — Settings, Calculator — is not an executable this
/// can start with a token, and goes through the shell in either
/// mode, said plainly rather than claimed de-elevated.
///
/// The fixed Task Manager shortcut is the one program started with
/// this agent's own rights in admin mode, because Windows
/// auto-elevates that exact System32 program anyway; the caller
/// proves the file and supplies no arguments. The targets are
/// exactly the non-admin ones: a fixed resolved
/// program, a program registered at the PC, or a pinned shortcut's
/// target with the arguments it was pinned with. Nothing in a
/// launch arrived from the phone but an opaque id.
/// </summary>
/// <summary>How an executable launch from the admin agent ended:
/// the started process where there is one, the route really taken,
/// and the de-elevated start's Win32 error where it refused.</summary>
internal sealed record ExecutableLaunch(
    int? ProcessId, AppLaunchRoute Route, int Error);

internal static class Elevation
{
    public static bool IsAdmin { get; } = ReadIsAdmin();

    private static bool ReadIsAdmin()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity)
                .IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                       or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>This process's integrity level, read once: what UIPI
    /// will and will not let it post to, in the log beside the mode
    /// so "run as administrator" can be checked rather than argued.</summary>
    public static uint? OwnIntegrity { get; } = IntegrityOfHandle(GetCurrentProcess());

    /// <summary>One process's integrity level — its token's mandatory
    /// label, last sub-authority — or null where Windows will not
    /// open the process or its token, which a protected program's
    /// refusal honestly is. Query rights alone, in either mode; the
    /// mode of another agent is read this way too, never from its
    /// file name, because the ordinary executable run as
    /// administrator is high whatever it is called.</summary>
    public static uint? IntegrityOf(int processId)
    {
        var process = OpenProcess(
            0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return IntegrityOfHandle(process);
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    private static uint? IntegrityOfHandle(IntPtr process)
    {
        if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token))
        {
            return null;
        }

        var buffer = IntPtr.Zero;
        try
        {
            // TokenIntegrityLevel: asked its size first, then read.
            _ = GetTokenInformation(token, 25, IntPtr.Zero, 0, out var length);
            if (length is <= 0 or > 4096)
            {
                return null;
            }

            buffer = Marshal.AllocHGlobal(length);
            if (!GetTokenInformation(token, 25, buffer, length, out _))
            {
                return null;
            }

            // TOKEN_MANDATORY_LABEL is a SID_AND_ATTRIBUTES: the SID
            // first, whose last sub-authority is the level.
            var sid = Marshal.ReadIntPtr(buffer);
            if (sid == IntPtr.Zero || !IsValidSid(sid))
            {
                return null;
            }

            var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            return count == 0
                ? null
                : (uint)Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }

            _ = CloseHandle(token);
        }
    }

    /// <summary>The data folder kept the person's own, whichever
    /// executable made it first: the signed-in account is granted
    /// full control with inheritance, so switching from the admin
    /// agent back to the non-admin one can never lock the pairing or
    /// the layouts away. A folder whose ACL Windows will not move
    /// costs this guard alone; the stores still say their own
    /// failures.</summary>
    public static void EnsureUserAccess(string data)
    {
        try
        {
            Directory.CreateDirectory(data);
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not { } user)
            {
                return;
            }

            var folder = new DirectoryInfo(data);
            var security = folder.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            folder.SetAccessControl(security);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Security.SecurityException
                                       or PlatformNotSupportedException)
        {
            // Inherited access from the profile is the ordinary case.
        }
    }

    /// <summary>One real executable from the admin agent: de-elevated,
    /// elevated only where its own manifest demanded it, or refused
    /// where neither may happen. The process id is for the foreground
    /// rights hand-off alone; the route and Windows' own error are
    /// for the log, because the version that discarded them could
    /// not tell a token failure from a program's own refusal.</summary>
    public static ExecutableLaunch StartExecutable(
        string executable, string arguments, string workingDirectory)
    {
        var (processId, error) = StartDeElevated(executable, arguments, workingDirectory);
        if (processId is not null)
        {
            return new ExecutableLaunch(processId, AppLaunchRoute.DeElevated, 0);
        }

        if (AgentModeRules.AfterDeElevationFailure(error) != AppLaunchRoute.Elevated)
        {
            return new ExecutableLaunch(null, AppLaunchRoute.Refuse, error);
        }

        return new ExecutableLaunch(
            StartWithOwnRights(executable, arguments, workingDirectory),
            AppLaunchRoute.Elevated, error);
    }

    /// <summary>One executable with this process's own token, started
    /// directly: no shell, no association, and only the arguments
    /// the agent itself supplied. Callers name why this program may
    /// have the agent's rights; nothing here decides that.</summary>
    public static int? StartWithOwnRights(
        string executable, string arguments, string workingDirectory)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Normal,
            WorkingDirectory = workingDirectory,
        });
        return process?.Id;
    }

    /// <summary>One real executable with the person's own
    /// non-elevated token and no other route, for the switch back to
    /// the non-admin agent: started direct from here it would inherit
    /// this process's administrator token and be the admin agent in
    /// all but name, and <see cref="StartExecutable"/>'s elevated
    /// answer to a demanding manifest is exactly what a switch to
    /// the safer default may never do. A failure is the caller's to
    /// say plainly, with this agent still running.</summary>
    public static (int? ProcessId, int Error) StartWithoutAdminRights(
        string executable, string arguments, string workingDirectory) =>
        StartDeElevated(executable, arguments, workingDirectory);

    private static (int? ProcessId, int Error) StartDeElevated(
        string executable, string arguments, string workingDirectory)
    {
        var token = InteractiveUserToken();
        if (token == IntPtr.Zero)
        {
            return (null, Marshal.GetLastWin32Error());
        }

        var environment = IntPtr.Zero;
        try
        {
            _ = CreateEnvironmentBlock(out environment, token, false);
            var startup = new StartupInfo
            {
                Size = Marshal.SizeOf<StartupInfo>(),
                Desktop = @"winsta0\default",
                Flags = 0x00000001, // STARTF_USESHOWWINDOW
                ShowWindow = 1, // SW_SHOWNORMAL
            };
            var commandLine = new StringBuilder(
                $"\"{executable}\"{(arguments.Length > 0 ? " " + arguments : string.Empty)}");
            if (!CreateProcessWithTokenW(
                    token, 0, executable, commandLine,
                    environment == IntPtr.Zero ? 0u : 0x00000400u, // CREATE_UNICODE_ENVIRONMENT
                    environment,
                    workingDirectory.Length > 0 ? workingDirectory : null,
                    ref startup, out var started))
            {
                return (null, Marshal.GetLastWin32Error());
            }

            _ = CloseHandle(started.Thread);
            _ = CloseHandle(started.Process);
            return ((int)started.ProcessId, 0);
        }
        finally
        {
            if (environment != IntPtr.Zero)
            {
                _ = DestroyEnvironmentBlock(environment);
            }

            _ = CloseHandle(token);
        }
    }

    /// <summary>The person's non-elevated primary token: UAC's linked
    /// limited token first, the shell's in this session where there
    /// is none (UAC off, or a token with no link). Zero where Windows
    /// gives neither, which refuses the launch rather than elevating
    /// it.</summary>
    private static IntPtr InteractiveUserToken()
    {
        if (OpenProcessToken(GetCurrentProcess(), 0x0008 /* TOKEN_QUERY */, out var own))
        {
            try
            {
                var linked = IntPtr.Zero;
                if (GetTokenInformation(own, 19 /* TokenLinkedToken */,
                        ref linked, IntPtr.Size, out _)
                    && linked != IntPtr.Zero)
                {
                    var primary = Primary(linked);
                    _ = CloseHandle(linked);
                    if (primary != IntPtr.Zero)
                    {
                        return primary;
                    }
                }
            }
            finally
            {
                _ = CloseHandle(own);
            }
        }

        var session = Process.GetCurrentProcess().SessionId;
        foreach (var shell in Process.GetProcessesByName("explorer"))
        {
            using (shell)
            {
                try
                {
                    if (shell.SessionId != session
                        || !OpenProcessToken(shell.Handle,
                            0x0002 | 0x0008, // TOKEN_DUPLICATE | TOKEN_QUERY
                            out var token))
                    {
                        continue;
                    }

                    try
                    {
                        return Primary(token);
                    }
                    finally
                    {
                        _ = CloseHandle(token);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception
                                               or InvalidOperationException)
                {
                    // A shell that ended mid-list; another may answer.
                }
            }
        }

        return IntPtr.Zero;
    }

    private static IntPtr Primary(IntPtr token) =>
        DuplicateTokenEx(token,
            0x0001 | 0x0002 | 0x0008 | 0x00020000, // ASSIGN_PRIMARY|DUPLICATE|QUERY|READ_CONTROL
            IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */,
            out var primary)
            ? primary
            : IntPtr.Zero;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public uint X;
        public uint Y;
        public uint XSize;
        public uint YSize;
        public uint XCountChars;
        public uint YCountChars;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort Reserved2;
        public IntPtr Reserved2Pointer;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(
        IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr token, int informationClass, ref IntPtr information,
        int length, out int returned);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr token, int informationClass, IntPtr information,
        int length, out int returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsValidSid(IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(
        IntPtr token, uint access, IntPtr attributes, int impersonationLevel,
        int tokenType, out IntPtr duplicate);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(
        out IntPtr environment, IntPtr token,
        [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [DllImport("userenv.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(
        IntPtr token, uint logonFlags, string application,
        StringBuilder commandLine, uint creationFlags, IntPtr environment,
        string? workingDirectory, ref StartupInfo startup,
        out ProcessInformation started);
}
