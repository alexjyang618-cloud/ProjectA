using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cue.Core.Session;
using Cue.Core.Voice;

namespace Cue.Core;

/// <summary>The words a setting may hold. Another word gives the default. A new choice has to be added here as well.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class OneOfAttribute(params string[] words) : Attribute { public string[] Words => words; }

/// <summary>The numbers Cue can live with, both ends included. Wider than what the settings window offers.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class WithinAttribute(double least, double most) : Attribute { public bool Holds(double x) => x >= least && x <= most; }

/// <summary>A key, or a list of keys: what no keyboard could send, or what would make typing impossible, is left out.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class KeysAttribute : Attribute;

/// <summary>Empty gives the default.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class NeededAttribute : Attribute;

/// <summary>Whether Cue asks before something. A value that makes no sense is a yes, whatever the default is.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class CautiousAttribute : Attribute;

public enum SettingsState
{
    /// <summary>All of it was read, or there is no file yet.</summary>
    Fine,
    /// <summary>Some values made no sense and are at their defaults.</summary>
    Some,
    /// <summary>The file was broken; these are the settings as they were before the last change.</summary>
    Older,
    /// <summary>The file was broken and there was nothing older.</summary>
    Lost,
    /// <summary>The file is there, but could not be opened. It must not be written over.</summary>
    Unread,
}

/// <param name="PutBack">The settings that are at their defaults because their value made no sense, named as the owner knows them.</param>
public sealed record SettingsRead(Settings Settings, SettingsState State, IReadOnlyList<string> PutBack)
{
    /// <summary>What the owner should hear about it, or null.</summary>
    public string? Words => State switch
    {
        SettingsState.Some when PutBack.Count == 1 => $"One setting made no sense and is back at its default: {PutBack[0]}. The rest is as it was.",
        SettingsState.Some when PutBack.Count <= 4 => $"These settings made no sense and are back at their defaults: {string.Join(", ", PutBack)}. The rest is as it was.",
        SettingsState.Some => $"{PutBack.Count} settings made no sense and are back at their defaults. Have a look at Cue's settings.",
        SettingsState.Older => "The settings file was damaged. Cue uses the one from before your last change.",
        SettingsState.Lost => "The settings file was damaged, so all settings are back at their defaults. Right-click the icon by the clock to change them.",
        SettingsState.Unread => "Another program keeps Cue's settings file open, so not all settings may be right yet. Cue tries again by itself.",
        _ => null,
    };
}

/// <summary>
/// Reads settings.json one field at a time, so that a wrong value costs only itself. What this version does not know is kept and
/// saved again: whoever goes back to an older Cue for a day loses nothing.
/// </summary>
internal static partial class SettingsFile
{
    private static readonly PropertyInfo[] Fields = [.. typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.Name is not (nameof(Settings.Unknown) or nameof(Settings.Asks)))];

    public static string PathIn(string folder) => Path.Combine(folder, "settings.json");

    public static SettingsRead Read(string folder)
    {
        var path = PathIn(folder);
        string? text;
        try { text = SmallFile.Text(path, 5); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings", e);
            // There is a file, so this owner has been here before: no welcome window.
            return new(Before(path) ?? new Settings { Onboarded = true }, SettingsState.Unread, []);
        }
        if (text is null) return new(new(), SettingsState.Fine, []);
        var putBack = new List<string>();
        var settings = Parse(text, putBack);
        if (settings is not null && putBack.Count == 0) return new(settings, SettingsState.Fine, []);
        SmallFile.KeepBroken(path, Path.Combine(folder, "settings.broken.json"));
        if (settings is not null) return new(settings, SettingsState.Some, putBack);
        return Before(path) is { } older ? new(older, SettingsState.Older, []) : new(new Settings { Onboarded = Welcomed().IsMatch(text) }, SettingsState.Lost, []);
    }

    private static Settings? Before(string path)
    {
        try { return SmallFile.Text(SmallFile.Backup(path), 2) is { } text ? Parse(text, []) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Null when the text is no JSON object at all.</summary>
    internal static Settings? Parse(string text, List<string> putBack)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var held = new Dictionary<string, JsonElement>();
            foreach (var p in doc.RootElement.EnumerateObject()) held[p.Name] = p.Value;
            var settings = new Settings();
            var kinds = Fields.Where(Cautious).Any(f => held.ContainsKey(NameOf(f)));
            foreach (var field in Fields)
            {
                // Null means that nothing was chosen.
                if (!held.Remove(NameOf(field), out var given) || given.ValueKind == JsonValueKind.Null) continue;
                var sound = true;
                if (Value(given, field.PropertyType) is { } value && Usable(field, value, ref sound) is { } usable) field.SetValue(settings, usable);
                else { sound = false; if (Cautious(field)) field.SetValue(settings, true); }
                if (!sound) putBack.Add(Label(field.Name));
            }
            // Not one of the fields, because it is only written. Left among what is unknown it would stand in the file twice.
            if (held.Remove("askFirst", out var first)) settings = settings with { Asks = WithFirst(settings.Asks, kinds, first, putBack) };
            return held.Count == 0 ? settings : settings with { Unknown = held.ToDictionary(p => p.Key, p => p.Value.Clone()) };
        }
        // A name with half an emoji in it cannot be read at all.
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    private static bool Cautious(PropertyInfo field) => field.IsDefined(typeof(CautiousAttribute));

    /// <summary>
    /// An older Cue has one switch for all kinds, askFirst. In a file that has nothing else it says Careful or Full access. Beside the switches
    /// of this version it says whether an older one was used since: a yes, where all of them say no, was given there and brings back Careful.
    /// A no beside switches that are on takes nothing away. Where the two differ, the stricter one holds.
    /// </summary>
    /// <param name="kinds">The file knows the kinds.</param>
    private static Kinds WithFirst(Kinds asks, bool kinds, JsonElement first, List<string> putBack)
    {
        if (first.ValueKind == JsonValueKind.Null) return asks;
        var said = Value(first, typeof(bool)) as bool?;
        if (said is null) putBack.Add(Label(nameof(Settings.AskFirst)));
        if (said == false) return kinds ? asks : Kinds.None;
        return asks == Kinds.None ? Levels.Careful : asks;
    }

    private static string NameOf(PropertyInfo field) => JsonNamingPolicy.CamelCase.ConvertName(field.Name);

    /// <summary>Null when the value is of another kind. A number or a yes in quotation marks is meant as one.</summary>
    private static object? Value(JsonElement e, Type type)
    {
        var said = e.ValueKind == JsonValueKind.String ? Claude.Json.Text(e).Trim() : null;
        if (type == typeof(string)) return e.ValueKind == JsonValueKind.String ? Claude.Json.Text(e) : null;
        if (type == typeof(bool)) return e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : bool.TryParse(said, out var yes) ? yes : null;
        if (type == typeof(int) || type == typeof(double))
        {
            double number;
            if (e.ValueKind == JsonValueKind.Number ? !e.TryGetDouble(out number) : !double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return null;
            // A number too large for the file would make every later save fail.
            if (!double.IsFinite(number)) return null;
            return type == typeof(double) ? number : Math.Abs(number) <= int.MaxValue ? (int)Math.Round(number) : null;
        }
        if (type == typeof(IReadOnlyList<string>))
            return e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(Claude.Json.Text).Where(x => !string.IsNullOrWhiteSpace(x)).ToList() : null;
        try { return e.Deserialize(type, Settings.Options); }
        catch (Exception x) when (x is JsonException or NotSupportedException or ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>The value as Cue can use it, or null. 'sound' turns false when a part of it had to go.</summary>
    private static object? Usable(PropertyInfo field, object value, ref bool sound)
    {
        if (field.GetCustomAttribute<OneOfAttribute>() is { } words && value is string word) return words.Words.FirstOrDefault(w => w.Equals(word.Trim(), StringComparison.OrdinalIgnoreCase));
        if (field.GetCustomAttribute<WithinAttribute>() is { } range && !range.Holds(Convert.ToDouble(value, CultureInfo.InvariantCulture))) return null;
        if (field.GetCustomAttribute<NeededAttribute>() is not null && value is string needed && string.IsNullOrWhiteSpace(needed)) return null;
        if (field.GetCustomAttribute<KeysAttribute>() is not null)
        {
            if (value is string one) return Key(one);
            if (value is IReadOnlyList<string> many)
            {
                var keys = many.Select(Key).OfType<string>().Distinct().ToList();
                sound = many.All(k => Key(k) is not null);
                return keys.Count > 0 ? keys : null;
            }
        }
        return value;
    }

    private static string? Key(string id) => KeySpec.Parse(id) is { Sensible: true } key ? key.Id : null;

    /// <summary>The setting as the settings window calls it.</summary>
    private static string Label(string field) => field switch
    {
        nameof(Settings.TalkKeys) => "the talk keys", nameof(Settings.TypeKey) => "the key for typing", nameof(Settings.SilenceMs) => "quiet before sending", nameof(Settings.MicMode) => "sound of the microphone",
        nameof(Settings.DictateTidy) => "tidying what you dictate", nameof(Settings.KeepTakes) => "keeping requests with their sound", nameof(Settings.Words) => "your own words", nameof(Settings.OpenMic) => "listening after an answer", nameof(Settings.WakeWord) => "the wake word", nameof(Settings.HeadStart) => "starting before you finish", nameof(Settings.Speak) => "speak answers",
        nameof(Settings.VoiceSpeed) => "speed of the voice", nameof(Settings.QuietOthers) => "turning other programs down", nameof(Settings.Pictures) => "pictures of the screen",
        nameof(Settings.AskFirst) => "asking first", nameof(Settings.AskPayments) => "asking before payments", nameof(Settings.AskSending) => "asking before sending", nameof(Settings.AskDeleting) => "asking before deleting", nameof(Settings.AskInstalling) => "asking before installing and running", nameof(Settings.AskSecurity) => "asking before security and accounts",
        nameof(Settings.AskAnything) => "asking before everything else (on now)",
        nameof(Settings.WebSearch) => "searching the web", nameof(Settings.Brain) => "what Cue thinks with", nameof(Settings.DailySoftLimit) => "daily limit", nameof(Settings.OwnerName) => "your name",
        _ => Capital().Replace(field, m => (m.Index > 0 ? " " : "") + m.Value.ToLowerInvariant()),
    };

    [GeneratedRegex("[A-Z]")] private static partial Regex Capital();
    [GeneratedRegex("\"onboarded\"\\s*:\\s*true")] private static partial Regex Welcomed();
}

/// <summary>
/// The settings in force and their file. A change counts at once; the file follows. A file that could not be read is read again
/// before anything is written over it, and what was changed meanwhile is then changed in it.
/// </summary>
public sealed class SettingsKeeper
{
    private readonly Lock gate = new(), writing = new();
    private readonly string folder;
    /// <summary>What was changed while the file could not be read; null once it was.</summary>
    private List<Func<Settings, Settings>>? meanwhile;
    private Settings now;
    private bool dirty;

    public SettingsKeeper(string folder) : this(folder, TimeSpan.FromSeconds(3)) { }

    internal SettingsKeeper(string folder, TimeSpan again)
    {
        this.folder = folder;
        var read = SettingsFile.Read(folder);
        (now, Trouble) = (read.Settings, read.Words);
        if (read.State == SettingsState.Unread) { meanwhile = []; _ = Task.Run(() => TryAgainAsync(again)); }
        // Written once in its right form, or the owner would hear of the same thing at every start.
        else if (read.State != SettingsState.Fine) { dirty = true; _ = Task.Run(Save); }
    }

    public Settings Now => Volatile.Read(ref now);

    /// <summary>What was wrong with the file at the start, for the owner, or null.</summary>
    public string? Trouble { get; }

    /// <summary>The settings before and after. On the thread that made the change.</summary>
    public event Action<Settings, Settings>? Changed;

    public void Change(Func<Settings, Settings> change)
    {
        Settings before, after;
        lock (gate)
        {
            before = now; after = change(before);
            if (before == after) return;
            Volatile.Write(ref now, after);
            meanwhile?.Add(change);
            dirty = true;
        }
        _ = Task.Run(Save);
        Changed?.Invoke(before, after);
    }

    /// <summary>Writes the newest settings if they are not in the file yet. False when that did not work; the next call tries again.</summary>
    public bool Save()
    {
        if (!CatchUp()) return false;
        lock (writing)
        {
            Settings next;
            lock (gate) { if (!dirty) return true; dirty = false; next = now; }
            try { next.Save(folder); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error("settings", e);
                lock (gate) dirty = true;
                return false;
            }
        }
    }

    /// <summary>True when the file has been read, now or before.</summary>
    private bool CatchUp()
    {
        Settings before, after;
        lock (writing)
        {
            lock (gate) if (meanwhile is null) return true;
            var read = SettingsFile.Read(folder);
            if (read.State == SettingsState.Unread) return false;
            lock (gate)
            {
                before = now;
                after = meanwhile!.Aggregate(read.Settings, (s, change) => change(s));
                dirty |= read.State != SettingsState.Fine;
                meanwhile = null;
                Volatile.Write(ref now, after);
            }
        }
        Changed?.Invoke(before, after);
        return true;
    }

    private async Task TryAgainAsync(TimeSpan again)
    {
        for (var n = 0; n < 200; n++)
        {
            await Task.Delay(again).ConfigureAwait(false);
            if (Save()) return;
        }
    }
}
