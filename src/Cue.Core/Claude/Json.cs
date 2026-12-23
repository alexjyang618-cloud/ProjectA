using System.Text.Json;

namespace Cue.Core.Claude;

/// <summary>Reading JSON that may miss anything.</summary>
internal static class Json
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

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
