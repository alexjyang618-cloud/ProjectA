using System.Text.RegularExpressions;

namespace Cue.Core.Language;

/// <summary>
/// Which kinds a question is of, and whether the owner wants it. Every question of the rules goes through <see cref="Wants"/>.
/// <para>
/// A step may break several rules, and with some kinds switched off the first of them can be one that nobody asks about: a program that is
/// called "Pay now". So a rule whose question is not wanted decides nothing, and the next one has its turn. Where one question stands for
/// several things, it has all their kinds, and any of them is enough. What cannot be made out is of every kind.
/// </para>
/// </summary>
public sealed partial class Safety
{
    /// <summary>The settings this step is judged by. Until the first one: ask about everything.</summary>
    private Settings settings = new();
    /// <summary>A rule matched and the owner does not want its question: the step is of this risk all the same.</summary>
    private Risk silent;

    /// <summary>The question, when the owner wants to be asked about one of these kinds. Null: go on with the next rule.</summary>
    private Verdict? Wants(Kinds kinds, string what, string? detail = null)
    {
        if (settings.AsksFor(kinds)) return Verdict.Ask(kinds, what, detail);
        // It is no question that the owner answers, so nothing that follows may take it for one.
        if (asking != Risk.None) (silent, asking) = (asking, Risk.None);
        return null;
    }

    /// <summary>The same where no other rule follows.</summary>
    private Verdict Ask(Kinds kinds, string what, string? detail = null) => Wants(kinds, what, detail) ?? Verdict.Allow;

    /// <summary>What the rules for names and addresses say, without a question that nobody wants.</summary>
    private Verdict Heed(Verdict v) => v.Ruling == Ruling.Ask && !settings.AsksFor(v.Kinds) ? Verdict.Allow : v;

    /// <summary>
    /// A button whose name does not say what it is about: "Submit" and "Confirm" pay where there is something to pay. Nobody has read the
    /// words of this page: then they may speak of money.
    /// </summary>
    private static Kinds Paying(ScreenState seen) =>
        seen.Text is not { } text || Surface.Money(seen) || Total(seen).Length > 0 || CheckoutPage().IsMatch(seen.Url ?? "") || CheckoutPage().IsMatch(seen.Title)
        || seen.Controls.Any(c => Surface.Sensitive(c) || Priced().IsMatch(c.Label) || RiskyWords.Of(c.Label, c.Role).Risk == Risk.Buy) || TradePage().IsMatch(text) || Dialogs.Costs(text) ? Kinds.Pay : Kinds.None;

    /// <summary>All that a press of this button would be.</summary>
    /// <param name="also">What Claude called it, or what the picture says there.</param>
    private static Kinds Of((Risk Risk, string Phrase) by, string label, ScreenState seen, string? also = null)
    {
        var kinds = RiskyWords.KindsOf(by);
        if (also is { Length: > 0 } && RiskyWords.Of(also, "button") is { Risk: not Risk.None } other) kinds |= RiskyWords.KindsOf(other);
        if (by.Risk is Risk.Submit or Risk.Grant or Risk.None) kinds |= Paying(seen);
        // Money is sent with the same word as a mail.
        if (by.Risk is Risk.Send or Risk.Post or Risk.Share && Surface.Money(seen)) kinds |= Kinds.Pay;
        if (Surface.Account(seen) || AccountName().IsMatch(RiskyWords.Fold(label))) kinds |= Kinds.Secure;
        // The words beside it say more than its name: "Remove", and "she will no longer have access".
        if (Dialogs.Consequence(label, seen) is { } line) kinds |= Dialogs.KindsOf(line, Kinds.None);
        return kinds;
    }

    /// <summary>Of several buttons, when nobody knows which one a key presses.</summary>
    private static Kinds Of(IEnumerable<Control> buttons, ScreenState seen) =>
        buttons.Aggregate(Kinds.None, (all, c) => all | Of(RiskyWords.Of(RiskyWords.MeantBy(c.Label) is { } meant && c.Role == Control.Words ? meant : c.Label, c.Role == Control.Words ? "button" : c.Role), c.Label, seen));

    /// <summary>
    /// The step changes something, so it is what the owner wants to be asked about who wants to be asked about everything. Named are the steps that
    /// only look, read, think or answer: a new one asks until somebody has thought about it.
    /// </summary>
    internal static bool Changes(Step step, string request) => step switch
    {
        Step.Look or Step.Read or Step.See or Step.Wait or Step.Hover or Step.Scroll or Step.Show => false,
        Step.Find or Step.Search or Step.Calc or Step.Weather or Step.Clipboard or Step.Scene { Act: SceneAct.List } => false,
        Step.Say or Step.Card or Step.Ask or Step.Note or Step.Hard or Step.Done => false,
        // "Is the wifi on?", how full the battery is. They look something up; everything else that system does is seen or heard.
        Step.System s => Pc.SystemWord.Parse(s.What) is not { Asks: true },
        Step.Run r => !ShellRules.ReadOnly(r.Command, request),
        _ => true,
    };

    [GeneratedRegex(@"\b(?:accounts?|konto|compte|cuenta|conta|passwords?|passwort|mot de passe|contrasena)\b")] private static partial Regex AccountName();
    [GeneratedRegex(@"\b(?:checkout|check out|cart|basket|payments?|billing|purchase|orders?|invoice|kasse|warenkorb|zahlung|bestellung|paiement|panier|commande|pago|carrito|pedido|pagamento|carrello|ordine|carrinho|afrekenen|winkelwagen|betaling|bestelling|kassa|varukorg|kurv|platnosc|koszyk)\b", RegexOptions.IgnoreCase)] private static partial Regex CheckoutPage();
}
