namespace Cue.Core.Pc;

/// <summary>What became of a paste.</summary>
public enum Pasted
{
    /// <summary>The app fetched the text.</summary>
    Taken,
    /// <summary>Someone fetched it, perhaps only a clipboard manager.</summary>
    Perhaps,
    /// <summary>Nobody asked for it yet. The app has no text cursor, does not paste, or is busy and still will.</summary>
    Ignored,
    /// <summary>The clipboard was not free, or what is on it could not have been given back. Nothing was tried.</summary>
    Unavailable,
}

/// <summary>Who asks the clipboard for the text.</summary>
public enum Asker { Target, Nameless, Other }

/// <summary>What Cue may do once it stops counting on a paste.</summary>
public enum Withdrawn
{
    /// <summary>A paste that comes late brings nothing. Typing the text cannot double it.</summary>
    Safe,
    /// <summary>The app took the text after all.</summary>
    Taken,
    /// <summary>The text may still arrive, so it must not be typed.</summary>
    Unsure,
}

/// <summary>What to do with the owner's clipboard now.</summary>
public enum Custody { Hold, PutBack, Leave }

/// <summary>
/// The states of one paste. Pressing Ctrl+V only puts keys into a queue: a busy app comes to them seconds later and then pastes
/// whatever lies on the clipboard. So the owner's clipboard comes back only when the keys can no longer be on their way, and before
/// Cue types the text instead, it makes the clipboard offer nothing.
///
/// Times are milliseconds since the keys were pressed. Knows nothing of Windows; <c>Paster</c> tells it what happened.
/// </summary>
/// <param name="web">The window shows web content. Browsers fetch the text without saying who they are.</param>
/// <param name="direct">The window that answers is the one that pastes, see <see cref="Speaks"/>.</param>
public sealed class PasteWatch(bool web, bool direct)
{
    /// <summary>So long nobody has to have asked before a paste counts as ignored; twice that when the app does not answer.</summary>
    public const int Patience = 2000;
    /// <summary>An app looks at the text first and then fetches it once more.</summary>
    public const int Twice = 90, WebTwice = 300;
    /// <summary>Someone else fetched it first. Windows does not ask again when the app does, so waiting is all that is left.</summary>
    public const int AfterOthers = 900;
    /// <summary>
    /// An app answers one question before it comes to its keys, so one answer proves nothing. Answers in a row over this time do. After
    /// the text was withdrawn nobody waits any more, and the proof may take longer.
    /// </summary>
    public const int Calm = 400, CalmWithdrawn = 1200;
    /// <summary>A browser answers for a page that is stuck. Its answers say nothing about the page, so only time does.</summary>
    public const int Apart = 6000;
    /// <summary>An app that has not answered for two minutes is closed rather than waited for, and the owner wants to go on.</summary>
    public const int Most = 120_000;
    private const int FewestAnswers = 4;

    private long? target, nameless, other, answered, calmFrom, withdrawn;
    private Pasted? result;
    private int answers;
    private bool busy, replaced, closed, late;

    /// <summary>Someone fetched the text, or, once it was withdrawn, nothing.</summary>
    public void Fetched(Asker who, long ms)
    {
        if (who == Asker.Target) target ??= ms;
        // From here on only the app itself is a sign. Whoever has no name may be a clipboard manager looking at the change.
        else if (withdrawn is not null) return;
        else if (who == Asker.Other) other ??= ms;
        else { nameless ??= ms; late |= result is not null; }
    }

    /// <summary>The app was asked for a sign of life at this time.</summary>
    public void Probed(bool answer, long ms)
    {
        busy = !answer;
        if (!answer) { calmFrom = null; answers = 0; return; }
        answered = ms;
        calmFrom ??= ms;
        answers++;
    }

    /// <summary>Something else was copied meanwhile. That stays, and Cue has no say any more in what a late paste brings.</summary>
    public void Replaced() => replaced = true;

    /// <summary>The window is gone, and its keys with it.</summary>
    public void Closed() => closed = true;

    /// <summary>The app answered without a break for this long, up to now and since <paramref name="from"/>.</summary>
    private bool CalmFor(int span, long from) => !busy && answered is { } last && calmFrom is { } first && answers >= FewestAnswers && last - Math.Max(first, from) >= span;

    /// <summary>What to tell the one who waits, or null: wait on. The first answer stays.</summary>
    /// <param name="hung">Windows calls the app hung.</param>
    public Pasted? Result(long ms, bool hung)
    {
        if (result is not null) return result;
        var ready =
            target is { } at ? ms >= at + Twice && (answered >= at + Twice || ms >= at + 1300 || closed)
            : closed || web && nameless is { } n && ms > n + WebTwice
            || (nameless ?? other) is not null && ms > AfterOthers
            || ms > (hung || busy ? 2 * Patience : Patience);
        if (!ready) return null;
        return result = target is not null ? Pasted.Taken : nameless is not null || other is not null ? Pasted.Perhaps : Pasted.Ignored;
    }

    /// <summary>
    /// Cue wants to type the text instead. Null: make the clipboard offer nothing, say <see cref="Emptied"/>, and typing is safe.
    /// </summary>
    public Withdrawn? Withdraw(long ms)
    {
        if (withdrawn is not null || closed) return Withdrawn.Safe;
        if (target is not null) return Withdrawn.Taken;
        // Someone without a name came for it after the waiting was over: most likely the app, and then the text is on its way in.
        if (late) return Withdrawn.Unsure;
        if (replaced) return direct && ms >= Calm && CalmFor(Calm, 0) ? Withdrawn.Safe : Withdrawn.Unsure;
        return null;
    }

    /// <summary>The clipboard offers nothing from now on.</summary>
    public void Emptied(long ms) => withdrawn ??= ms;

    /// <summary>Whether the owner's clipboard can come back.</summary>
    public Custody Keep(long ms)
    {
        if (replaced) return Custody.Leave;
        if (closed || ms >= Most) return Custody.PutBack;
        // It came for the text, so the keys have arrived. It gets the time to look twice and to finish.
        if (target is { } at) return ms >= at + Twice && (answered >= at + Twice || ms >= at + 5000) ? Custody.PutBack : Custody.Hold;
        // What nobody withdrew went in, as far as anyone can tell.
        if (withdrawn is null && !direct && nameless is { } n && ms > n + WebTwice && CalmFor(Calm, 0)) return Custody.PutBack;
        var from = withdrawn ?? 0;
        if (direct) return CalmFor(withdrawn is null ? Calm : CalmWithdrawn, from) ? Custody.PutBack : Custody.Hold;
        return ms >= from + Apart && CalmFor(Calm, from) ? Custody.PutBack : Custody.Hold;
    }

    private static readonly HashSet<string> Remote = new(StringComparer.OrdinalIgnoreCase)
    {
        "mstsc.exe", "msrdc.exe", "vmconnect.exe", "vmware.exe", "vmware-view.exe", "vmplayer.exe", "virtualboxvm.exe", "anydesk.exe", "teamviewer.exe", "parsecd.exe", "wfica32.exe", "rustdesk.exe",
    };

    /// <summary>
    /// The window that answers is the one that pastes. Not so for a page, which has a process of its own; for Java, whose windows answer
    /// while the program is busy; and for the window of another PC.
    /// </summary>
    public static bool Speaks(string exe, string windowClass, bool web, bool browser) =>
        !web && !browser && !Remote.Contains(exe) && !windowClass.StartsWith("SunAwt", StringComparison.Ordinal) && !windowClass.StartsWith("Mozilla", StringComparison.Ordinal)
        && !windowClass.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
}
