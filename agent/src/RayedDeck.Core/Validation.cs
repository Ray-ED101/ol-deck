using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RayedDeck.Core;

/// <summary>Input validation at the protocol boundary.</summary>
public static class Validation
{
    public const int MaxDeviceNameLength = 64;

    /// <summary>A pairing code is exactly six ASCII digits.</summary>
    public static bool IsValidPairingCode(string? code) =>
        code is { Length: 6 } && code.All(c => c is >= '0' and <= '9');

    public static bool IsValidVolumeLevel(int? level) => level is >= 0 and <= 100;

    /// <summary>
    /// The seek target from a <c>POST /api/v1/media/seek</c> body, strictly:
    /// an object whose <c>positionMs</c> is a JSON whole number that fits a
    /// long and is not negative. A missing field, a string (even a numeric
    /// one), a fraction, or a negative value is rejected rather than
    /// coerced. Clamping to the track is the media session's job, since
    /// only it knows the duration.
    /// </summary>
    public static bool TryParseSeekPositionMs(JsonElement body, out long positionMs)
    {
        positionMs = 0;
        return body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty("positionMs", out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out positionMs)
            && positionMs >= 0;
    }

    /// <summary>
    /// The session a <c>POST /api/v1/media/select</c> body asks for,
    /// strictly: an object whose one property is <c>id</c>, either an
    /// opaque session id in the exact shape the agent issues, or null
    /// for automatic. A missing or extra field, a number, or a string
    /// that is not an issued id's shape — an app id or a path, say — is
    /// rejected rather than interpreted. Whether a well-shaped id still
    /// names a living session is the media session's job, since only a
    /// fresh reading knows. A true return with a null
    /// <paramref name="id"/> is the automatic request.
    /// </summary>
    public static bool TryParseMediaSelect(JsonElement body, out string? id)
    {
        id = null;
        if (body.ValueKind != JsonValueKind.Object
            || body.EnumerateObject().Count() != 1
            || !body.TryGetProperty("id", out var value))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.String
            || !MediaSessionIds.IsValidId(value.GetString()))
        {
            return false;
        }

        id = value.GetString();
        return true;
    }

    /// <summary>
    /// One <c>POST /api/v1/app-volume</c> body, strictly: an object
    /// carrying only <c>id</c>, <c>level</c> and <c>muted</c>, each once,
    /// where the id is an opaque session id in the exact shape the agent
    /// issues and at least one of the other two is really set — a level
    /// a whole number from 0 to 100, a mute a JSON boolean. Absent and
    /// null both mean "leave that one alone". An extra or repeated
    /// field, a process id or a path where the id belongs, a string or a
    /// fraction where the level belongs, a number where the mute belongs,
    /// or a body asking for no change at all is rejected rather than
    /// interpreted. Whether a well-shaped id still names a living
    /// session is the audio device's job, since only a fresh reading
    /// knows.
    /// </summary>
    public static bool TryParseAppVolume(JsonElement body, out AppVolumeRequest? request)
    {
        request = null;
        if (body.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in body.EnumerateObject())
        {
            if (property.Name is not ("id" or "level" or "muted")
                || !fields.TryAdd(property.Name, property.Value))
            {
                return false;
            }
        }

        if (!fields.TryGetValue("id", out var idValue)
            || idValue.ValueKind != JsonValueKind.String
            || !CustomAppRules.IsValidId(idValue.GetString()))
        {
            return false;
        }

        int? level = null;
        if (fields.TryGetValue("level", out var levelValue)
            && levelValue.ValueKind != JsonValueKind.Null)
        {
            if (levelValue.ValueKind != JsonValueKind.Number
                || !levelValue.TryGetInt32(out var parsed)
                || !IsValidVolumeLevel(parsed))
            {
                return false;
            }

            level = parsed;
        }

        bool? muted = null;
        if (fields.TryGetValue("muted", out var mutedValue)
            && mutedValue.ValueKind != JsonValueKind.Null)
        {
            if (mutedValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return false;
            }

            muted = mutedValue.GetBoolean();
        }

        if (level is null && muted is null)
        {
            return false;
        }

        request = new AppVolumeRequest(idValue.GetString()!, level, muted);
        return true;
    }

    /// <summary>One <c>POST /api/v1/brightness</c> body, strictly: an
    /// object carrying only an opaque display id and a whole level
    /// from 0 to 100. A monitor name, a device path, an extra field or
    /// a fraction is a 400 rather than something interpreted.</summary>
    public static bool TryParseBrightness(
        JsonElement body, out string? id, out int level)
    {
        id = null;
        level = 0;
        if (ExactFields(body, "id", "level") is not { } fields
            || fields["id"].ValueKind != JsonValueKind.String
            || !CustomAppRules.IsValidId(fields["id"].GetString())
            || fields["level"].ValueKind != JsonValueKind.Number
            || !fields["level"].TryGetInt32(out level)
            || !IsValidVolumeLevel(level))
        {
            return false;
        }

        id = fields["id"].GetString();
        return true;
    }

    /// <summary>One <c>POST /api/v1/audio-default</c> body, strictly: an
    /// opaque endpoint id and a kind that is exactly "output" or
    /// "input", nothing else in the object.</summary>
    public static bool TryParseAudioDefault(
        JsonElement body, out string? id, out string? kind)
    {
        id = null;
        kind = null;
        if (ExactFields(body, "id", "kind") is not { } fields
            || fields["id"].ValueKind != JsonValueKind.String
            || !CustomAppRules.IsValidId(fields["id"].GetString())
            || fields["kind"].ValueKind != JsonValueKind.String
            || fields["kind"].GetString() is not ("output" or "input"))
        {
            return false;
        }

        id = fields["id"].GetString();
        kind = fields["kind"].GetString();
        return true;
    }

    /// <summary>An object's fields when they are exactly the ones named,
    /// each once: nothing unknown, nothing missing, nothing repeated.</summary>
    private static Dictionary<string, JsonElement>? ExactFields(
        JsonElement body, params string[] names)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in body.EnumerateObject())
        {
            if (!names.Contains(property.Name)
                || !fields.TryAdd(property.Name, property.Value))
            {
                return null;
            }
        }

        return fields.Count == names.Length ? fields : null;
    }

    /// <summary>
    /// Normalizes a device name for display/storage: trims, drops control
    /// characters, caps the length, and falls back to "Android".
    /// </summary>
    public static string NormalizeDeviceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Android";
        }

        var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            return "Android";
        }

        return cleaned.Length <= MaxDeviceNameLength
            ? cleaned
            : cleaned[..MaxDeviceNameLength].TrimEnd();
    }

    /// <summary>
    /// Cleans the device name a paired phone sends in the
    /// <c>X-Deck-Device-Name</c> header (its model name): printable ASCII
    /// only, trimmed, capped. Returns null when nothing usable remains,
    /// so a blank or garbled header can never overwrite a known name with
    /// a fallback.
    /// </summary>
    public static string? CleanDeviceName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var cleaned = new string(name.Where(c => c is >= ' ' and <= '~').ToArray()).Trim();
        if (cleaned.Length > MaxDeviceNameLength)
        {
            cleaned = cleaned[..MaxDeviceNameLength].TrimEnd();
        }

        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>
    /// Cleans the default output device's friendly name as Windows reports
    /// it (a driver supplied that string, so it is not trusted as-is), at
    /// the usual 64 UTF-16 units. Null when nothing printable remains, so
    /// the phone shows no name rather than an invented one.
    /// </summary>
    public static string? CleanOutputDeviceName(string? name) =>
        CleanDisplayName(name, MaxDeviceNameLength);

    /// <summary>
    /// Cleans a name some other program supplied — a driver, a playing
    /// app — before the panel shows it. Unlike the phone's header name
    /// this keeps real Unicode, because such names are localized, but
    /// drops control, format (including bidi overrides), unassigned and
    /// line/paragraph separator characters, folds every run of
    /// whitespace to one space, and caps the result at
    /// <paramref name="maxLength"/> UTF-16 units without splitting a
    /// surrogate pair. Null when nothing printable remains.
    /// </summary>
    public static string? CleanDisplayName(string? name, int maxLength)
    {
        if (string.IsNullOrEmpty(name) || maxLength <= 0)
        {
            return null;
        }

        var cleaned = new StringBuilder();
        var pendingSpace = false;
        foreach (var rune in name.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                // Remembered, not written: leading and trailing runs and
                // whitespace around dropped characters leave nothing.
                pendingSpace = cleaned.Length > 0;
                continue;
            }

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                continue;
            }

            var next = cleaned.Length + (pendingSpace ? 1 : 0) + rune.Utf16SequenceLength;
            if (next > maxLength)
            {
                break;
            }

            if (pendingSpace)
            {
                cleaned.Append(' ');
                pendingSpace = false;
            }

            cleaned.Append(rune);
        }

        return cleaned.Length == 0 ? null : cleaned.ToString();
    }
}
