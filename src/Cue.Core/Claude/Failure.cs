using System.Globalization;

namespace Cue.Core.Claude;

/// <summary>Why there is no answer. Message is for the owner. Again: a fresh process may well succeed. OneModel: the limit is for this model only.</summary>
internal sealed record Failure(BrainState State, string Message, bool Again = false, DateTimeOffset? Resets = null, bool OneModel = false)
{
    public BrainException ToException() => new(State, Message);

    public static readonly Failure NotInstalled = new(BrainState.NotInstalled,
        $"Claude Code is not installed. Open PowerShell, run \"{ClaudeLocator.InstallCommand}\", sign in, and try again.");
    public static readonly Failure OnlyScript = new(BrainState.NotInstalled,
        $"Only npm's script version of Claude Code is here, and Cue needs the native one. Open PowerShell, run \"{ClaudeLocator.InstallCommand}\", and try again.");
    public static readonly Failure SignedOut = new(BrainState.SignedOut,
        $"Claude Code is signed out. Open a terminal, run \"{ClaudeLocator.SignInCommand}\", and try again.");
    public static readonly Failure NoPlan = new(BrainState.Broken,
        "Claude will not take requests on your plan. It may have ended, or a payment is due: check claude.ai/settings/billing.");
    public static readonly Failure Offline = new(BrainState.Offline, "I can't reach Claude. Check your internet connection and try again.");
    public static readonly Failure Busy = new(BrainState.Broken, "Claude is overloaded right now. Wait a moment and try again.");
    public static readonly Failure Silent = new(BrainState.Broken, "Claude did not answer in time. Try again.", Again: true);
    public static readonly Failure TooLong = new(BrainState.Broken, "That was more than Claude can read at once. Try a smaller piece.");
    public static readonly Failure TooSlow = new(BrainState.Broken, "That took too long, so I stopped it. Try asking for a smaller part.");
    public static readonly Failure Declined = new(BrainState.Broken, "Claude would not do that. Try saying it another way.");
    /// <summary>Lines may already have run, so the request must not start over.</summary>
    public static readonly Failure BrokeOff = new(BrainState.Broken, "Claude's answer broke off halfway. Check what is done, then ask again.");
    public static readonly Failure Stopped = new(BrainState.Broken, "Claude Code stopped unexpectedly. Try again.", Again: true);
    /// <summary>It does not know one of Cue's switches: nearly always too old, but a new one may have dropped it.</summary>
    public static readonly Failure TooOld = new(BrainState.Broken, "Your Claude Code does not fit this Cue. Open a terminal, run \"claude update\", and try again. If that does not help, install the newest Cue.");
    public static readonly Failure NoStart = new(BrainState.Broken, "Claude Code would not start. Open a terminal, run \"claude\", and see what it says.", Again: true);

    /// <summary>From the error Claude Code reports for a turn. Its own field names come first; its words are only a fallback.</summary>
    public static Failure From(string error, string api, int? status, string words, string model, DateTimeOffset? resets, string limit, DateTimeOffset now)
    {
        bool Says(string s) => words.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (api == "usage_limit_reached" || Says("hit your") && Says("limit") || Says("usage limit reached") || Says("out of extra usage") || Says("out of usage")) return Limit(resets, limit, now);
        if (error == "oauth_org_not_allowed" || error == "billing_error" || Says("credit balance")) return NoPlan;
        if (error == "authentication_failed" || status == 401 || Says("not logged in") || Says("/login")) return SignedOut;
        if (api == "connection_failed" || Says("connection error") || Says("ENOTFOUND") || Says("ECONNREFUSED") || Says("ETIMEDOUT")) return Offline;
        if (error == "model_not_found" || status == 404) return new(BrainState.Broken, $"Your plan cannot use the model \"{model}\". Choose another one in Cue's settings.");
        if (status == 413 || Says("prompt is too long") || Says("context limit")) return TooLong;
        if (error is "rate_limit" or "overloaded" or "server_error" || status is 429 or >= 500) return Busy;
        return new(BrainState.Broken, "Claude could not answer that. Try again.");
    }

    public static Failure Limit(DateTimeOffset? resets, string limit, DateTimeOffset now)
    {
        var one = limit.StartsWith("seven_day_", StringComparison.Ordinal);
        var which = limit switch { "five_hour" => "5-hour limit", "seven_day" => "weekly limit", _ when one => $"weekly limit for {limit[10..].Replace('_', ' ')}", _ => "usage limit" };
        var when = resets is { } r && r > now ? $" It resets {When(r, now)}." : " Try again later.";
        return new(BrainState.LimitReached, $"You have reached your Claude plan's {which}.{when}", Resets: resets > now ? resets : null, OneModel: one);
    }

    /// <summary>"at 14:30", "tomorrow at 9:00" or "on Monday at 9:00", in the owner's time and clock style.</summary>
    internal static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var (a, n) = (at.ToLocalTime(), now.ToLocalTime());
        var time = a.ToString("t", CultureInfo.CurrentCulture).Replace('\u202F', ' ');
        return (a.Date - n.Date).Days switch
        {
            <= 0 => $"at {time}",
            1 => $"tomorrow at {time}",
            < 7 => $"on {a.ToString("dddd", CultureInfo.InvariantCulture)} at {time}",
            _ => $"on {a.ToString("d MMMM", CultureInfo.InvariantCulture)} at {time}",
        };
    }

    /// <summary>The process ended by itself. The last lines of its error stream usually say why.</summary>
    public static Failure FromExit(IReadOnlyList<string> errors)
    {
        var words = string.Join('\n', errors);
        bool Says(string s) => words.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Says("unknown option") || Says("unknown argument")) return TooOld;
        if (Says("not logged in") || Says("/login") || Says("authentication")) return SignedOut;
        return Stopped;
    }
}
