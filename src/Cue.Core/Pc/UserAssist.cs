using System.Buffers.Binary;

namespace Cue.Core.Pc;

/// <summary>
/// Windows counts how often each program and shortcut was started (the UserAssist registry key). The names are written in ROT13
/// and the counts in a 72-byte record. Only used on this PC, to put the owner's apps first.
/// </summary>
public static class UserAssist
{
    /// <summary>The key of one record: a lower-case shortcut or exe file name, or an app id.</summary>
    public static string Key(string valueName)
    {
        var plain = string.Create(valueName.Length, valueName, (span, s) =>
        {
            for (int i = 0; i < s.Length; i++)
                span[i] = s[i] switch
                {
                    >= 'a' and <= 'z' => (char)('a' + (s[i] - 'a' + 13) % 26),
                    >= 'A' and <= 'Z' => (char)('A' + (s[i] - 'A' + 13) % 26),
                    var c => c,
                };
        });
        return AppCatalog.FileName(plain).ToLowerInvariant();
    }

    /// <summary>How much this is used now: starts and time in front, halved for every 30 days since the last start. 0 for a record that is not one.</summary>
    public static double Score(ReadOnlySpan<byte> data, DateTime nowUtc)
    {
        if (data.Length < 68) return 0;
        var runs = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        var focusMs = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
        var last = BinaryPrimitives.ReadInt64LittleEndian(data[60..]);
        if (runs < 0 || runs > 1_000_000 || last < 0 || last > DateTime.MaxValue.ToFileTimeUtc()) return 0;
        // What starts with Windows, or was started by another program or by Cue, has time in front but no start. It counts half.
        if (last == 0) return runs == 0 && focusMs < int.MaxValue ? Math.Min(focusMs / 600_000.0, 200) / 2 : 0;
        var days = Math.Max(0, (nowUtc - DateTime.FromFileTimeUtc(last)).TotalDays);
        return (runs + Math.Min(focusMs / 600_000.0, 200)) * Math.Pow(0.5, days / 30);
    }
}
