using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cue.Core.Scenes;

/// <summary>
/// Scenes as files people can read and edit. Reading forgives: a missing, misspelled or odd part is left out and the rest
/// of the scene still loads. Only text that is not JSON at all gives null.
/// </summary>
public static class SceneJson
{
    private static readonly JsonSerializerOptions Writing = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Reading = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 };

    public static string Write(Scene s)
    {
        var o = new JsonObject { ["name"] = s.Name };
        if (s.LeftOff.Length > 0) o["leftOff"] = s.LeftOff;
        if (s.Opened is { } opened) o["opened"] = Stamp(opened);
        if (s.Wrapped is { } wrapped) o["wrapped"] = Stamp(wrapped);
        if (s.Seen is { } seen) o["seen"] = Stamp(seen);
        if (s.TimesOpened > 0) o["timesOpened"] = s.TimesOpened;
        if (s.TimeSpent > TimeSpan.Zero) o["timeSpent"] = TimeSpan.FromSeconds(Math.Round(s.TimeSpent.TotalSeconds)).ToString("c", CultureInfo.InvariantCulture);
        var mood = new JsonObject();
        if (s.Mood.Volume is { } v) mood["volume"] = v;
        if (s.Mood.Dark is { } d) mood["dark"] = d;
        if (s.Mood.Music.Length > 0) mood["music"] = s.Mood.Music;
        if (s.Mood.Accent.Length > 0) mood["accent"] = s.Mood.Accent;
        if (s.Mood.Off) mood["off"] = true;
        if (mood.Count > 0) o["mood"] = mood;
        o["items"] = new JsonArray([.. s.Items.Select(Write)]);
        return o.ToJsonString(Writing) + "\n";
    }

    private static JsonNode Write(SceneItem i)
    {
        var o = new JsonObject { ["kind"] = i.Kind.ToString().ToLowerInvariant(), ["what"] = i.What };
        if (i.Exe.Length > 0) o["exe"] = i.Exe;
        if (i.Profile.Length > 0) o["profile"] = i.Profile;
        if (i.Title.Length > 0) o["title"] = i.Title;
        if (i.Slot is { } s) o["slot"] = char.ToLowerInvariant(s.ToString()[0]) + s.ToString()[1..];
        if (i.Place is { } p) o["place"] = new JsonObject { ["x"] = Round(p.X), ["y"] = Round(p.Y), ["w"] = Round(p.W), ["h"] = Round(p.H) };
        if (i.Monitor > 0) o["monitor"] = i.Monitor;
        if (i.Minimized) o["minimized"] = true;
        if (i.Tabs.Count > 0) o["tabs"] = new JsonArray([.. i.Tabs.Select(t => (JsonNode?)JsonValue.Create(t))]);
        return o;
    }

    private static double Round(double v) => double.IsFinite(v) ? Math.Round(v, 4) : 0;
    private static string Stamp(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    /// <param name="fallbackName">The file's name, used when the scene inside has none.</param>
    public static Scene? Read(string json, string fallbackName)
    {
        JsonObject? o;
        try { o = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true }, Reading) as JsonObject; }
        catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
        if (o is null) return null;
        // An edited file may hold a key twice, and then none can be read. That is a broken file and not an empty scene.
        try { _ = o.Count; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
        var name = Text(o, "name").Trim();
        var mood = Child(o, "mood") as JsonObject;
        var volume = mood is null ? null : Number(mood, "volume");
        return new Scene
        {
            Name = name.Length > 0 ? name : fallbackName,
            LeftOff = Text(o, "leftOff"),
            Opened = Time(o, "opened"),
            Wrapped = Time(o, "wrapped"),
            Seen = Time(o, "seen"),
            TimesOpened = (int)Math.Clamp(Number(o, "timesOpened") ?? 0, 0, 1_000_000),
            TimeSpent = Span(o, "timeSpent"),
            Mood = new SceneMood
            {
                Volume = volume is { } v ? (int)Math.Clamp(Math.Round(v), 0, 100) : null,
                Dark = mood is null ? null : Flag(mood, "dark"),
                Music = mood is null ? "" : Text(mood, "music").Trim(),
                Accent = mood is not null && Accents.IsColor(Text(mood, "accent").Trim()) ? Text(mood, "accent").Trim() : "",
                Off = mood is not null && Flag(mood, "off") == true,
            },
            Items = Child(o, "items") is JsonArray items ? [.. items.OfType<JsonObject>().Select(ReadItem).OfType<SceneItem>().Take(40)] : [],
        };
    }

    private static SceneItem? ReadItem(JsonObject o)
    {
        var what = Text(o, "what").Trim();
        if (what.Length == 0) return null;
        return new SceneItem
        {
            What = what,
            Kind = Enum.TryParse<PutKind>(Letters(Text(o, "kind")), true, out var k) && Enum.IsDefined(k) ? k : Guess(what),
            Exe = Text(o, "exe").Trim().ToLowerInvariant(),
            Profile = Text(o, "profile").Trim(),
            Title = Text(o, "title"),
            Slot = Letters(Text(o, "slot")) is { Length: > 0 } s && Enum.TryParse<Slot>(s, true, out var slot) && Enum.IsDefined(slot) ? slot : null,
            Place = Place(Child(o, "place")),
            Monitor = (int)Math.Clamp(Number(o, "monitor") ?? 0, 0, 15),
            Minimized = Flag(o, "minimized") ?? false,
            Tabs = Child(o, "tabs") is JsonArray tabs ? [.. tabs.OfType<JsonValue>().Select(t => Said(t)?.Trim() ?? "").Where(t => t.Length > 0).Take(60)] : [],
        };
    }

    private static PutKind Guess(string what) => what.Contains("://") ? PutKind.Url : what.Length > 2 && what[1] == ':' || what.StartsWith('\\') ? PutKind.File : PutKind.App;

    // "top left" and "top-left" are fine too.
    private static string Letters(string s) => string.Concat(s.Where(char.IsLetter));

    private static Box? Place(JsonNode? n)
    {
        double[] v;
        if (n is JsonObject o)
        {
            if (Number(o, "x") is not { } x || Number(o, "y") is not { } y || Number(o, "w") is not { } w || Number(o, "h") is not { } h) return null;
            v = [x, y, w, h];
        }
        else if (n is JsonArray { Count: 4 } a) v = [.. a.Select(e => e is JsonValue j && j.TryGetValue<double>(out var d) ? d : double.NaN)];
        else return null;
        return v.All(double.IsFinite) && v[2] is > 0.02 and <= 2 && v[3] is > 0.02 and <= 2 && v[0] is > -1 and < 2 && v[1] is > -1 and < 2 ? new Box(v[0], v[1], v[2], v[3]) : null;
    }

    private static JsonNode? Child(JsonObject o, string key)
    {
        // The same in one of its parts costs only that part.
        try { return o.TryGetPropertyValue(key, out var n) ? n : null; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    private static string Text(JsonObject o, string key) => Child(o, key) is JsonValue v ? Said(v) ?? "" : "";

    /// <summary>Not TryGetValue with a string: a title with half an emoji in it would throw.</summary>
    private static string? Said(JsonValue v) => v.TryGetValue<JsonElement>(out var e) && e.ValueKind == JsonValueKind.String ? Claude.Json.Text(e) : null;

    private static double? Number(JsonObject o, string key)
    {
        if (Child(o, key) is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d) && double.IsFinite(d)) return d;
        return Said(v) is { } s && double.TryParse(s.TrimEnd('%', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && double.IsFinite(d) ? d : null;
    }

    private static bool? Flag(JsonObject o, string key)
    {
        if (Child(o, key) is not JsonValue v) return null;
        if (v.TryGetValue<bool>(out var b)) return b;
        return Said(v) is { } s && bool.TryParse(s, out b) ? b : null;
    }

    private static DateTime? Time(JsonObject o, string key) =>
        DateTime.TryParse(Text(o, key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t) && t.Year is > 2000 and < 3000 ? t : null;

    private static TimeSpan Span(JsonObject o, string key)
    {
        if (TimeSpan.TryParse(Text(o, key), CultureInfo.InvariantCulture, out var t) && t > TimeSpan.Zero) return t;
        return Child(o, key) is JsonValue v && v.TryGetValue<double>(out var min) && min is > 0 and < 1e7 ? TimeSpan.FromMinutes(min) : TimeSpan.Zero;
    }
}

/// <summary>Colours for title cards. A scene without its own gets one from its name, the same every time.</summary>
public static class Accents
{
    private static readonly string[] Palette = ["#6C8CFF", "#22B8A6", "#F2994A", "#E8618C", "#8E7CF0", "#4FB3E8", "#D9A441", "#5BBF6A"];

    public static string For(Scene scene) => scene.Mood.Accent.Length > 0 ? scene.Mood.Accent : For(scene.Name);

    // string.GetHashCode changes on every start.
    public static string For(string name) => Palette[(int)(SceneNames.Norm(name).Aggregate(2166136261u, (h, c) => (h ^ c) * 16777619u) % (uint)Palette.Length)];

    public static bool IsColor(string s) => s.Length == 7 && s[0] == '#' && s.Skip(1).All(char.IsAsciiHexDigit);
}
