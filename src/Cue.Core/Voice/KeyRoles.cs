namespace Cue.Core.Voice;

public enum KeyRole { Talk, Dictate, Type }

/// <summary>Which key does what: one key can only do one thing.</summary>
public static class KeyRoles
{
    /// <summary>What this key already does besides <paramref name="role"/>, or null. "win+alt" and "alt+win" are the same key.</summary>
    public static KeyRole? Other(Settings settings, string key, KeyRole role)
    {
        if (role != KeyRole.Talk && settings.TalkKeys.Any(Same)) return KeyRole.Talk;
        if (role != KeyRole.Dictate && settings.DictateKeys.Any(Same)) return KeyRole.Dictate;
        return role != KeyRole.Type && Same(settings.TypeKey) ? KeyRole.Type : null;
        bool Same(string other) => KeySpec.Parse(other) is { } a && KeySpec.Parse(key) is { } b ? a.Main == b.Main && a.Mods == b.Mods : other == key;
    }

    /// <summary>The settings with this key added to the ones that talk or dictate, or in the place of the one that opens the box.</summary>
    public static Settings With(Settings settings, string key, KeyRole role) => role switch
    {
        KeyRole.Talk => settings with { TalkKeys = [.. settings.TalkKeys.Where(k => k != key), key] },
        KeyRole.Dictate => settings with { DictateKeys = [.. settings.DictateKeys.Where(k => k != key), key] },
        _ => settings with { TypeKey = key },
    };
}
