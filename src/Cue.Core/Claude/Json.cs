using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cue.Core.Claude;

/// <summary>Reading JSON that may miss anything.</summary>
internal static partial class Json
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Text(v) : null;

    /// <summary>A program that cuts a text by its length can cut an emoji in half, and GetString throws on such a half. It costs only itself.</summary>
    public static string Text(JsonElement text)
    {
        try { return text.GetString() ?? ""; }
        catch (InvalidOperationException) { return JsonSerializer.Deserialize<string>(Escapes().Replace(text.GetRawText(), m => m.Groups[1].Success ? "\ufffd" : m.Value)) ?? ""; }
    }

    /// <summary>Every escape in turn: a whole pair, then a half one, then anything else, so that an escaped backslash stays what it is.</summary>
    [GeneratedRegex(@"\\(?:u[Dd][89ABab][0-9A-Fa-f]{2}\\u[Dd][C-Fc-f][0-9A-Fa-f]{2}|(u[Dd][89A-Fa-f][0-9A-Fa-f]{2})|.)")]
    private static partial Regex Escapes();

    public static JsonElement Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    public static double? Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static int Int(this JsonElement e, string name) => (int)Math.Clamp(e.Num(name) ?? 0, 0, int.MaxValue);

    public static bool Is(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static DateTimeOffset? Time(this JsonElement e, string name) =>
        e.Num(name) is > 0 and < 100_000_000_000 and { } s ? DateTimeOffset.FromUnixTimeSeconds((long)s) : null;

    public static IEnumerable<JsonElement> List(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    public static IEnumerable<JsonProperty> Fields(this JsonElement e) => e.ValueKind == JsonValueKind.Object ? e.EnumerateObject() : [];
}
