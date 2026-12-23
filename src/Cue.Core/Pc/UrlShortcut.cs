// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Cue.Core.Pc;

/// <summary>Internet shortcut files (.url), as Steam, Epic and some installers put in the Start menu.</summary>
public static class UrlShortcut
{
    /// <summary>The address in the file, or null when there is none.</summary>
    public static Uri? Parse(string text)
    {
        var inside = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { inside = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase); continue; }
            if (inside && line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                return Uri.TryCreate(line[4..].Trim(), UriKind.Absolute, out var u) ? u : null;
        }
        return null;
    }
}
