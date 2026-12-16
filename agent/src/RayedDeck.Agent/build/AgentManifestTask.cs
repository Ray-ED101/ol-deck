using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

// Build-time MSBuild task (see AgentManifest.targets); it is not part
// of the agent assembly. One job in two tempers: read the
// requestedExecutionLevel a manifest or a finished executable really
// carries, and either discard a merged manifest left by the other
// flavor so it is merged again, or fail the build naming what was
// found. An executable's manifest is plain XML in its resources, so
// the same reading serves both; nothing is taken on trust from a
// property, a file name or a publish step's own say-so. Kept to old
// C# on purpose: CI publishes with Visual Studio MSBuild, whose
// inline-task compiler is not the project's.
public sealed class AgentManifestCheck : Task
{
    [Required]
    public string FilePath { get; set; } = string.Empty;

    [Required]
    public string ExpectedLevel { get; set; } = string.Empty;

    /// <summary>What is being read, for the message: the merged
    /// manifest, the built executable, the published one.</summary>
    [Required]
    public string What { get; set; } = string.Empty;

    /// <summary>Delete a wrong or unreadable file instead of failing,
    /// for the merged manifest before the merge: a missing output is
    /// the one thing MSBuild's incremental check cannot call up to
    /// date. A missing file is already that, and passes.</summary>
    public bool DiscardIfWrong { get; set; }

    public override bool Execute()
    {
        var levels = File.Exists(FilePath) ? Levels(FilePath) : null;
        if (levels != null && levels.Count == 1 && levels[0] == ExpectedLevel)
        {
            // High, so a CI log shows the level that was read back
            // rather than asking anyone to trust that it was.
            Log.LogMessage(MessageImportance.High,
                $"{What} requests {ExpectedLevel}, as this flavor must.");
            return true;
        }

        var found = levels == null
            ? "no file"
            : levels.Count == 0
                ? "no requestedExecutionLevel"
                : string.Join(", ", levels);
        if (DiscardIfWrong)
        {
            if (levels != null)
            {
                File.Delete(FilePath);
                Log.LogMessage(MessageImportance.High,
                    $"Discarded {What}: it carried {found}, not {ExpectedLevel} "
                    + "— the other flavor's merged manifest, which Clean does "
                    + "not remove. It will be merged again from this flavor's.");
            }

            return true;
        }

        Log.LogError(
            $"{What} must request {ExpectedLevel} and carries {found} "
            + $"({FilePath}). The two agents differ in exactly this line; "
            + "shipping it would ship the wrong mode under this name.");
        return false;
    }

    /// <summary>Every distinct execution level in the file, in the
    /// order met. Bytes read as UTF-8 with replacement: a manifest is
    /// ASCII XML whether it stands alone or sits in an executable's
    /// resources, and the binary around it cannot spell the element.
    /// Either quote, because mt.exe's spelling is its own.</summary>
    private static List<string> Levels(string path)
    {
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        var levels = new List<string>();
        foreach (Match match in Regex.Matches(text,
                     "<requestedExecutionLevel\\b[^>]*\\blevel\\s*=\\s*[\"']([^\"']+)[\"']"))
        {
            if (!levels.Contains(match.Groups[1].Value))
            {
                levels.Add(match.Groups[1].Value);
            }
        }

        return levels;
    }
}
