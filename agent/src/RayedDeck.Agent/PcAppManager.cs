using System.Windows;
using Microsoft.Win32;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Choosing, renaming and removing the programs a phone may open. This
/// lived in the agent window until v0.5.1; it belongs where the tiles
/// are made, so the editor's PC apps section is its only caller and the
/// main window only points there. The store, its ids and the logos are
/// exactly what they were — an app chosen in an earlier version keeps
/// its id, its tile and its picture.
///
/// Choosing a program is the whole security boundary, so it happens here
/// and only here: the Windows file picker, filtered to program files,
/// shortcuts not followed, the file checked on the disk, and a label the
/// person can edit before anything is saved.
/// </summary>
internal static class PcAppManager
{
    /// <summary>The app just added, or null when nothing was.</summary>
    public static CustomApp? Add(Window owner, AgentServer server)
    {
        var picker = new OpenFileDialog
        {
            Title = "Choose a program for the phone",
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false,
            DereferenceLinks = false,
        };
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (Directory.Exists(programs))
        {
            picker.InitialDirectory = programs;
        }

        if (picker.ShowDialog(owner) != true)
        {
            return null;
        }

        if (!CustomAppLauncher.IsPresent(picker.FileName))
        {
            WpfUi.Message(owner, "Add a PC app",
                "That is not a program file that is still there, so nothing "
                + "was added. Pick the program's own .exe file.");
            return null;
        }

        var label = AskLabel(
            owner, "Add a PC app",
            "The phone will see this name only, never where the program is.",
            CustomAppLauncher.DefaultLabel(picker.FileName));
        if (label is null)
        {
            return null;
        }

        CustomAppAddResult result;
        CustomApp? added;
        try
        {
            result = server.CustomApps.TryAdd(picker.FileName, label, out added);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed(owner, server);
            return null;
        }

        switch (result)
        {
            case CustomAppAddResult.Added:
                server.Log.Write(AgentLogLevel.Info, "custom-app-added",
                    $"count={server.CustomApps.Apps.Count}");
                return added;
            case CustomAppAddResult.Duplicate:
                WpfUi.Message(owner, "Add a PC app",
                "That program is already in the list. Rename it there if "
                    + "the name is what you wanted to change; the phone can "
                    + "place its tile more than once.");
                break;
            case CustomAppAddResult.Full:
                WpfUi.Message(owner, "Add a PC app",
                $"There are already {CustomAppRules.MaxApps} PC apps, "
                    + "which is the limit. Remove one first.");
                break;
            case CustomAppAddResult.StoreUnavailable:
                WpfUi.Message(owner, "Add a PC app",
                "The PC apps file could not be read this run, so apps "
                    + "cannot be changed rather than risk overwriting it.");
                break;
            default:
                WpfUi.Message(owner, "Add a PC app",
                "That program or name could not be used, so nothing was added.");
                break;
        }

        return null;
    }

    public static bool Rename(Window owner, AgentServer server, string id)
    {
        var app = server.CustomApps.Apps.FirstOrDefault(a => a.Id == id);
        if (app is null)
        {
            return false;
        }

        var label = AskLabel(
            owner, "Rename PC app",
            "Tiles already on the phone keep working and read the new name.",
            app.Label);
        if (label is null || !Change(owner, server, () => server.CustomApps.Rename(id, label)))
        {
            return false;
        }

        server.Log.Write(AgentLogLevel.Info, "custom-app-renamed",
            $"count={server.CustomApps.Apps.Count}");
        return true;
    }

    public static bool ConfirmRemove(Window owner, AgentServer server, string id)
    {
        var app = server.CustomApps.Apps.FirstOrDefault(a => a.Id == id);
        if (app is null)
        {
            return false;
        }

        if (!WpfUi.Confirm(owner, "Remove PC app",
                $"Remove {app.Label}?\n\nA tile for it on the phone will stop "
                + "working. The program itself is not uninstalled or changed.",
                "Remove", true)
            || !Change(owner, server, () => server.CustomApps.Remove(id)))
        {
            return false;
        }

        server.Log.Write(AgentLogLevel.Info, "custom-app-removed",
            $"count={server.CustomApps.Apps.Count}");
        return true;
    }

    /// <summary>One store change, with a save failure said plainly. The
    /// store changes nothing in memory when its file cannot be written,
    /// so the list on screen is still the list on disk.</summary>
    private static bool Change(Window owner, AgentServer server, Func<bool> change)
    {
        try
        {
            return change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed(owner, server);
            return false;
        }
    }

    private static void SaveFailed(Window owner, AgentServer server)
    {
        server.Log.Write(AgentLogLevel.Warning, "custom-apps-save-failed");
        WpfUi.Message(owner, "ol-DeckAgent",
            "The PC apps file could not be saved, so nothing was changed.");
    }

    /// <summary>The one text the agent asks for on its own: the label a
    /// PC app tile carries, started from the program's own name and
    /// editable before anything is saved. A blank or unprintable label
    /// is refused with the reason and asked again, rather than saving a
    /// tile nobody can read or silently inventing a name. Null is
    /// cancelled.</summary>
    private static string? AskLabel(Window owner, string title, string explanation, string initial)
    {
        var current = initial;
        while (true)
        {
            var entered = WpfUi.PromptText(
                owner, title, explanation, current, CustomAppRules.MaxLabelLength);
            if (entered is null)
            {
                return null;
            }

            if (CustomAppRules.CleanLabel(entered) is { } label)
            {
                return label;
            }

            current = entered;
            WpfUi.Message(owner, title, "Give the tile a name the phone can show.");
        }
    }
}
