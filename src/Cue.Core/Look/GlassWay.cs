namespace Cue.Core.Look;

/// <summary>What Windows and the PC say about blurring what lies behind a window.</summary>
/// <param name="Effects">Windows has such effects here. Null: it does not say.</param>
/// <param name="Fast">They are fast enough that it really shows them. Null: it does not say.</param>
/// <param name="NoCard">The processor draws the desktop, because there is no graphics card or no driver for it.</param>
/// <param name="Remote">The owner looks at this PC from another one.</param>
/// <param name="Saving">Windows saves energy.</param>
public readonly record struct GlassFacts(bool? Effects, bool? Fast, bool NoCard, bool Remote, bool Saving);

/// <summary>
/// Who blurs what is behind the glass of the overlay: Windows, or Cue itself. Windows leaves its blur out on some PCs and at some times, tells nobody,
/// and gives black instead: the glass was then one flat grey, whatever lay behind it. So it is used only where nothing speaks against it.
/// </summary>
public static class GlassWay
{
    /// <summary>Why Windows' blur cannot be used now, in words for the log. Null: it can.</summary>
    public static string? Against(GlassFacts now) => now switch
    {
        { Remote: true } => "this is a remote connection",
        { Saving: true } => "Windows saves energy",
        { NoCard: true } => "the desktop is drawn without a graphics card",
        { Effects: false } => "Windows has no effects here",
        { Fast: false } => "Windows' effects are slow here",
        { Effects: null } or { Fast: null } => "Windows does not say whether it can",
        _ => null,
    };

    /// <summary>
    /// Whether this is no graphics card but Windows' own stand-in, which has the processor draw. Microsoft makes no cards. Where the stand-in has the
    /// screen it does not call itself software, so the flag alone is not enough.
    /// </summary>
    /// <param name="maker">The number of who made it.</param>
    /// <param name="flags">As DXGI describes it.</param>
    public static bool StandIn(uint maker, uint flags)
    {
        const uint microsoft = 0x1414, software = 2;
        return maker == microsoft || (flags & software) != 0;
    }
}
