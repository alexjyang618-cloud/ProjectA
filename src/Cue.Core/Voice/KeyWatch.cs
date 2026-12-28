namespace Cue.Core.Voice;

public enum KeySignal
{
    TalkDown, TalkUp, TalkTapped, TalkAborted, TypeBox, Escape, TookOver,
    /// <summary>Send a key that means nothing (0xE8), so that letting go of Win or Alt does not open a menu.</summary>
    Mask,
    /// <summary>The key press that <see cref="KeyWatch.Record"/> waits for is complete: see <see cref="KeyWatch.Recorded"/>.</summary>
    Recorded,
    DictateDown, DictateUp, DictateTapped, DictateAborted,
}

/// <summary>
/// Decides what each key press of the owner means. It gets every key before other programs do and says what to keep from
/// them. No Windows calls: the hook feeds it, tests feed it too. One thread at a time.
/// </summary>
/// <param name="isDown">Whether Windows itself has the key as pressed now. Keys kept from other programs never show there.</param>
public sealed class KeyWatch(Func<uint, bool> isDown)
{
    /// <summary>
    /// A shorter press is a tap: talk hands-free. On the long side, because the two mistakes cost differently: a very short
    /// hold that counts as a tap still ends by itself, a slow tap that counts as a hold loses everything said after it.
    /// </summary>
    public const int TapMs = 350;
    /// <summary>The slowest auto-repeat Windows can be set to starts after a second. A key that goes down again later was let go unseen.</summary>
    private const int FreshMs = 1100;
    /// <summary>A click this soon after a held Ctrl or Win means Ctrl+click. Later it is the owner pointing while talking.</summary>
    private const int ClickMs = 1000;
    /// <summary>Keys that go down this close together were pressed by a machine.</summary>
    private const int MacroMs = 40;
    /// <summary>A little longer than the longest take of <see cref="Listener"/>.</summary>
    private const int LongestMs = Listener.MostMs + 5000;
    /// <summary>Longer than the slowest auto-repeat of the accessibility settings, which is 2 seconds.</summary>
    private const int SilentMs = 2500;
    /// <summary>Time for Windows to take note of a key press.</summary>
    private const int SeenMs = 150;
    private const uint RightCtrl = 0xA3;

    private readonly Dictionary<uint, long> down = [];      // key: time of the last down event
    private readonly HashSet<uint> kept = [];               // downs kept from other programs: their ups are kept too
    private readonly HashSet<uint> lifted = [];             // held by the owner, but Cue told Windows that they went up
    private uint repeating;                                 // the key whose auto-repeat came last, 0 after any other press
    private KeySpec[] talks = [];
    private KeySpec[] dictates = [];
    private readonly HashSet<uint> spent = [];              // keys of a dictation chord that is over, not let go yet
    private KeySpec? type;
    private KeySpec? held;
    private long heldAt;
    private bool copilotMods;                               // Windows had Win and Shift of the held Copilot key as pressed
    private bool recording;
    private Mods recordMods;
    private uint recordOnly;

    public bool Holding => held is not null;
    public string? Recorded { get; private set; }

    /// <summary>Entries that name no key are left out. With none left, right Ctrl works, so the owner is never locked out.</summary>
    /// <param name="off">Cue is paused: no key means anything. An empty list would not say that.</param>
    /// <param name="dictateKeys">Keys whose words are written at the cursor. One that is a talk key or the typing key already stays that.</param>
    public void Configure(IEnumerable<string> talkKeys, string typeKey, List<KeySignal> to, bool off = false, IEnumerable<string>? dictateKeys = null)
    {
        Reset(to);
        dictates = [];
        if (off) { (talks, type) = ([], null); return; }
        talks = [.. talkKeys.Select(KeySpec.Parse).OfType<KeySpec>().Distinct()];
        if (talks.Length == 0) talks = [KeySpec.Parse("rightctrl")!];
        type = KeySpec.Parse(typeKey);
        if (type is not null && talks.Any(t => t.Main == type.Main && t.Mods == type.Mods)) type = null;
        dictates = [.. (dictateKeys ?? []).Select(KeySpec.Parse).OfType<KeySpec>().Distinct().Where(d => !talks.Append(type).Any(t => t is not null && t.Main == d.Main && t.Mods == d.Mods))];
    }

    /// <summary>The screen was locked or the keys changed: whatever was held is over.</summary>
    public void Reset(List<KeySignal> to)
    {
        var (from, dictating) = (to.Count, Dictating);
        if (held is not null) to.Add(KeySignal.TalkAborted);
        held = null;
        Rename(to, from, dictating);
        spent.Clear();
        down.Clear();
        kept.Clear();
        lifted.Clear();
        repeating = 0;
    }

    /// <summary>
    /// Cue sends input of its own and lets go of the modifiers first, or a click would be a Ctrl+click. For Windows the talk key is up
    /// from then on, while the owner still holds it and talks.
    /// </summary>
    public void Lifted(uint vk) { if (down.ContainsKey(vk)) lifted.Add(vk); }

    private bool Held(uint vk) => isDown(vk) || lifted.Contains(vk);

    /// <summary>Waits for the owner to press the key they want. Nothing they press meanwhile reaches other programs.</summary>
    public void Record(bool on)
    {
        (recording, recordMods, recordOnly) = (on, Mods.None, 0);
        if (on) Recorded = null;
    }

    /// <param name="acting">Cue is working right now, so a key press in the window it works in means that the owner took over.</param>
    /// <param name="away">The owner is in another window than Cue. Their keys there stop nothing; only Escape does, wherever it is pressed.</param>
    /// <returns>True to keep the key from other programs.</returns>
    public bool Key(uint vk, uint scan, bool isKeyDown, long now, bool acting, List<KeySignal> to, bool away = false)
    {
        // Right Alt on many layouts (AltGr) comes with a left Ctrl that nobody pressed.
        if (vk == 0xA2 && scan == 0x21D) return false;
        var (from, dictating) = (to.Count, Dictating);
        // The last key of a chord repeats for as long as it is held, also when the other one is up. To Windows, Win would look alone then.
        if (isKeyDown && spent.Contains(vk) && down.TryGetValue(vk, out var last) && now - last < FreshMs) { down[vk] = now; return true; }
        spent.Remove(vk);
        var keep = isKeyDown ? Down(vk, now, acting, away, to) : Up(vk, now, to);
        Rename(to, from, dictating);
        return keep;
    }

    /// <summary>What is held is a dictation key. Everything about holding, tapping and losing it is as for a talk key; only the names differ.</summary>
    private bool Dictating => held is { } key && Array.IndexOf(dictates, key) >= 0;

    /// <summary>The press that was going on was a dictation: what was just said of its end gets that name.</summary>
    private void Rename(List<KeySignal> to, int from, bool dictating)
    {
        if (!dictating) return;
        for (var i = from; i < to.Count; i++)
        {
            if (to[i] is not (KeySignal.TalkUp or KeySignal.TalkTapped or KeySignal.TalkAborted)) continue;
            to[i] = to[i] switch { KeySignal.TalkUp => KeySignal.DictateUp, KeySignal.TalkTapped => KeySignal.DictateTapped, _ => KeySignal.DictateAborted };
            break;
        }
        if (!Dictating) spent.UnionWith(down.Keys.Where(k => KeySpec.ModOf(k) != Mods.None && !kept.Contains(k)));
    }

    private bool Down(uint vk, long now, bool acting, bool away, List<KeySignal> to)
    {
        var takes = acting && !away && KeySpec.ModOf(vk) == Mods.None && !Elsewhere(vk);
        var repeat = down.TryGetValue(vk, out var last) && now - last < FreshMs;
        down[vk] = now;
        repeating = repeat ? vk : 0;
        // A new press: what was said about the last one no longer counts. Its up may have been lost.
        if (!repeat) { lifted.Remove(vk); kept.Remove(vk); }
        // The repeats of a key that was down before are kept, but not its up: Windows waits for that one.
        if (recording) { if (!repeat) { kept.Add(vk); RecordDown(vk, to); } return true; }
        // Windows has a held modifier as pressed already, so its repeats tell nobody anything. And a repeat of Win after the
        // mask could look like Win alone again, which opens Start.
        if (repeat)
        {
            if (kept.Contains(vk) || held is not null && KeySpec.ModOf(vk) != Mods.None) return true;
            // Only a repeat that Windows gets makes a lifted key pressed again there.
            lifted.Remove(vk);
            return false;
        }

        // Meant for Cue: the app in front must not close a draft over it. And with Ctrl held, Esc would open the Start menu.
        if (vk == KeySpec.Escape && (held is not null || acting))
        {
            held = null;
            to.Add(KeySignal.Escape);
            kept.Add(vk);
            return true;
        }

        // The key was down all along and goes down again: its up got lost, and with it the end of that talk.
        if (held is not null && Part(held, vk)) End(now, to);
        else if (held is not null && !Elsewhere(vk))
        {
            held = null;
            // Said first: whoever hears that the talk is over knows by then whether that was a shortcut in the window Cue works in.
            if (takes && talks.Concat(dictates).Append(type).All(k => k?.Main != vk)) { to.Add(KeySignal.TookOver); takes = false; }
            to.Add(KeySignal.TalkAborted);
        }

        foreach (var talk in talks)
        {
            if (!Pressed(talk, vk, now)) continue;
            (held, heldAt, copilotMods) = (talk, now, false);
            to.Add(KeySignal.TalkDown);
            if (talk.NeedsMask) to.Add(KeySignal.Mask);
            if (talk.Swallow) kept.Add(vk);
            return talk.Swallow;
        }
        foreach (var key in dictates)
        {
            if (!Pressed(key, vk, now)) continue;
            (held, heldAt, copilotMods) = (key, now, false);
            to.Add(KeySignal.DictateDown);
            if (key.NeedsMask) to.Add(KeySignal.Mask);
            if (key.Swallow) kept.Add(vk);
            return key.Swallow;
        }
        if (type is not null && Pressed(type, vk, now))
        {
            to.Add(KeySignal.TypeBox);
            if (type.NeedsMask) to.Add(KeySignal.Mask);
            if (type.Swallow) kept.Add(vk);
            return type.Swallow;
        }
        if (vk == KeySpec.Escape) to.Add(KeySignal.Escape);
        else if (takes) to.Add(KeySignal.TookOver);
        return false;
    }

    /// <summary>The volume and media keys, and what laptops send for brightness and the like: they change nothing in the app where Cue works.</summary>
    private static bool Elsewhere(uint vk) => vk is >= 0xAD and <= 0xB3 or 0xFF;

    private bool Up(uint vk, long now, List<KeySignal> to)
    {
        down.Remove(vk);
        lifted.Remove(vk);
        var keep = kept.Remove(vk);
        if (held is not null && Part(held, vk)) End(now, to);
        if (recording && down.Keys.All(k => !kept.Contains(k))) RecordUp(to);
        return keep;
    }

    private void End(long now, List<KeySignal> to)
    {
        held = null;
        to.Add(now - heldAt < TapMs ? KeySignal.TalkTapped : KeySignal.TalkUp);
    }

    private static bool Part(KeySpec key, uint vk) => vk == key.Main || (key.Mods & KeySpec.ModOf(vk)) != 0;

    /// <summary>With this key down, is exactly the wanted key or combination pressed and nothing else?</summary>
    private bool Pressed(KeySpec key, uint vk, long now)
    {
        if (key.Main != 0 && key.Main != vk) return false;
        if (key.Chord && (KeySpec.ModOf(vk) & key.Mods) == 0) return false;
        var mods = Mods.None;
        var macro = true;
        foreach (var k in down.Keys.ToArray())
        {
            if (k == vk && !key.Chord) continue;
            // A key whose up never came, for example behind the lock screen, must not block the talk key for ever.
            if (k != vk && Gone(k, now)) { Forget(k); continue; }
            var mod = KeySpec.ModOf(k);
            if (mod == Mods.None) return false;
            mods |= mod;
            macro &= now - down[k] <= MacroMs;
        }
        // The Copilot key is Win+Shift+F23. Made into a right Ctrl by Windows or a tool, it can still press Win and Shift first.
        const Mods copilot = Mods.Win | Mods.Shift;
        return key.Copilot ? mods is Mods.None or copilot : mods == key.Mods || key.Main == RightCtrl && key.Mods == Mods.None && mods == copilot && macro;
    }

    /// <summary>A mouse button or the wheel, outside Cue's own windows.</summary>
    /// <param name="acting">Cue is working, and this was in the window it works in. A click in another one stops nothing.</param>
    public void Mouse(bool wheel, long now, bool acting, List<KeySignal> to)
    {
        var (from, dictating) = (to.Count, Dictating);
        if (acting && !wheel) to.Add(KeySignal.TookOver);
        if (held is { } key && (key.Chord || key.OnModifier) && now - heldAt < ClickMs) { held = null; to.Add(KeySignal.TalkAborted); }
        Rename(to, from, dictating);
    }

    /// <summary>Call about every 100 ms while <see cref="Holding"/>, else now and then: finds key-ups that never came.</summary>
    public void Tick(long now, List<KeySignal> to)
    {
        var (from, dictating) = (to.Count, Dictating);
        if (held is { } key && now - heldAt > SeenMs)
        {
            var mods = Mods.None;
            foreach (var k in down.Keys) if (Held(k)) mods |= KeySpec.ModOf(k);
            // F23 is kept from Windows, but the Win and Shift that the Copilot key presses with it are not.
            var both = (mods & (Mods.Win | Mods.Shift)) == (Mods.Win | Mods.Shift);
            var gone = key.Copilot ? copilotMods && !both : key.Swallow || key.Chord ? (mods & key.Mods) != key.Mods : !Held(key.Main);
            copilotMods |= key.Copilot && both;
            // A lifted key is up for Windows either way. But one that repeated all the time and is silent now was let go unseen.
            gone |= Part(key, repeating) && lifted.Contains(repeating) && now - down.GetValueOrDefault(repeating) > SilentMs;
            if (gone || now - heldAt > LongestMs) End(now, to);
        }
        if (held is null && !recording)
            foreach (var k in down.Keys.ToArray())
                if (Gone(k, now)) Forget(k);
        Rename(to, from, dictating);
        if (spent.Count > 0) spent.RemoveWhere(k => !down.ContainsKey(k));
    }

    /// <summary>
    /// The up of this key got lost, for example behind a prompt of Windows. Windows never had a kept key as pressed and has a lifted one
    /// as up, so for those only the time tells: a key that is held repeats itself.
    /// </summary>
    private bool Gone(uint k, long now) => !isDown(k) && now - down[k] > (kept.Contains(k) || lifted.Contains(k) ? FreshMs : SeenMs);

    /// <summary>It stays in <see cref="kept"/>: should its up come after all, other programs must not get half a key press.</summary>
    private void Forget(uint k) { down.Remove(k); lifted.Remove(k); }

    private void RecordDown(uint vk, List<KeySignal> to)
    {
        var mod = KeySpec.ModOf(vk);
        if (mod != Mods.None)
        {
            recordOnly = recordMods == Mods.None ? vk : 0;
            recordMods |= mod;
            return;
        }
        var mods = Mods.None;
        foreach (var k in down.Keys) mods |= KeySpec.ModOf(k);
        if (vk == KeySpec.Escape && mods == Mods.None) { Finish(null, to); return; }
        var id = vk == KeySpec.F23 && mods == (Mods.Win | Mods.Shift) ? "copilot" : KeySpec.NameOf(vk) is { } name ? KeySpec.Join(mods, name) : null;
        if (KeySpec.Parse(id) is { Sensible: true } key) Finish(key.Id, to);
        else (recordMods, recordOnly) = (Mods.None, 0);     // not a usable key: wait for another
    }

    private void RecordUp(List<KeySignal> to)
    {
        if (recordMods == Mods.None) return;
        var id = recordOnly != 0 ? KeySpec.NameOf(recordOnly) : KeySpec.Join(recordMods, null);
        if (KeySpec.Parse(id) is { Sensible: true } key) Finish(key.Id, to);
        else (recordMods, recordOnly) = (Mods.None, 0);
    }

    private void Finish(string? id, List<KeySignal> to)
    {
        recording = false;
        Recorded = id;
        to.Add(KeySignal.Recorded);
    }
}
