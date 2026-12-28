namespace Cue.Core;

/// <summary>
/// The kinds of action that Cue can ask about before it does them. A step can be several at once: "Submit" at a checkout sends and pays,
/// and it is asked about when any of its kinds is. Which kinds are asked about is <see cref="Settings.Asks"/>, and nothing else decides it.
/// </summary>
[Flags]
public enum Kinds
{
    None = 0,
    /// <summary>Buying, ordering, subscribing, moving money, and whatever carries a price.</summary>
    Pay = 1,
    /// <summary>Mail, messages, posts, calls, forms and sharing, and a file or a text of the owner's that a page would get.</summary>
    Send = 2,
    /// <summary>What is gone afterwards: deleted things, work that is not saved, what is open when the PC restarts.</summary>
    Delete = 4,
    /// <summary>Installing, removing and starting programs, and commands that change something.</summary>
    Run = 8,
    /// <summary>Protection, access for others, accounts and sign-outs, connections, passwords, the clipboard, and what Cue would keep in mind without the owner's word.</summary>
    Secure = 16,
    /// <summary>
    /// Everything else that changes something: opening, clicking, typing, moving windows. Asked about once for a request, before the first
    /// such step, by the runner. No rule of Safety is of this kind, because those are about one step each.
    /// </summary>
    Rest = 32,
}

/// <summary>
/// The choices at the top of the settings page, from the freest to the strictest. Each is only a name for a set of <see cref="Kinds"/>, so a
/// level and the switches below it can never say different things. Nothing but the settings page knows them. Custom: any other set.
/// </summary>
public enum Level { Full, PayAndSend, Careful, EveryTime, Custom }

public static class Levels
{
    /// <summary>What is asked about at the start, and what an older Cue asked about when it asked at all.</summary>
    public const Kinds Careful = Kinds.Pay | Kinds.Send | Kinds.Delete | Kinds.Run | Kinds.Secure;
    public const Kinds All = Careful | Kinds.Rest;

    /// <summary>Null for Custom, which is no set of its own.</summary>
    public static Kinds? Asks(this Level level) => level switch
    {
        Level.Full => Kinds.None, Level.PayAndSend => Kinds.Pay | Kinds.Send, Level.Careful => Careful, Level.EveryTime => All, _ => null,
    };

    public static Level Of(Kinds asks) => asks switch
    {
        Kinds.None => Level.Full, Kinds.Pay | Kinds.Send => Level.PayAndSend, Careful => Level.Careful, All => Level.EveryTime, _ => Level.Custom,
    };
}
