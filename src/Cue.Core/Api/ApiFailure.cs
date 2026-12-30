using System.Net;
using Anthropic.Exceptions;
using Anthropic.Models;
using Cue.Core.Claude;

namespace Cue.Core.Api;

/// <summary>What goes wrong on the way to the API, in the words of Failure. The API's own words are neither shown nor logged: they can quote the request.</summary>
internal static class ApiFailure
{
    public static readonly Failure NoKey = new(BrainState.SignedOut, "Cue has no API key yet. Paste one in Settings, This PC.");
    public static readonly Failure Refused = new(BrainState.SignedOut, "The API key was refused. Check it in Settings, This PC.");
    public static readonly Failure NoCredit = new(BrainState.Broken, "Your API account cannot pay for this. Add credit at platform.claude.com, and try again.");
    public static readonly Failure SpendLimit = new(BrainState.LimitReached, "Your API account has reached its spending limit for this month. Raise it at platform.claude.com, or choose Claude Code in Settings, This PC.");
    /// <summary>About one request: the next one may be fine.</summary>
    public static readonly Failure Odd = new(BrainState.Broken, "Claude could not answer that. Try again.");
    /// <summary>The connection was lost before Claude said anything, so the request may start over.</summary>
    public static readonly Failure Dropped = new(BrainState.Offline, Failure.Offline.Message, Again: true);

    public static Failure From(Exception e, string model, TimeSpan? retryAfter, DateTimeOffset now) => e switch
    {
        AnthropicEnforcedSpendLimitReachedException or AnthropicContractSpendLimitReachedException or AnthropicLinkedOrganizationSpendLimitReachedException => SpendLimit,
        AnthropicApiException a => Status(a.StatusCode, Kind(a), model, retryAfter, now),
        // The stream began well and then carried an error of its own.
        AnthropicServiceException s => Status(0, Kind(s), model, retryAfter, now),
        AnthropicIOException or HttpRequestException or IOException or OperationCanceledException or TimeoutException => Network.Up ? Dropped : Failure.Offline,
        _ => Odd,
    };

    private static string Kind(AnthropicServiceException e)
    {
        try { return e.Type?.Raw() ?? ""; } catch (AnthropicException) { return ""; }
    }

    private static Failure Status(HttpStatusCode status, string kind, string model, TimeSpan? retryAfter, DateTimeOffset now) => ((int)status, kind) switch
    {
        (402, _) or (_, "billing_error") => NoCredit,
        (401 or 403, _) or (_, "authentication_error" or "permission_error") => Refused,
        (404, _) or (_, "not_found_error") => new(BrainState.Broken, $"Your API account cannot use the model \"{model}\". Choose another one in Cue's settings."),
        (413, _) or (_, "request_too_large") => Failure.TooLong,
        (429, _) or (_, "rate_limit_error") => Limit(retryAfter, now),
        ( >= 500 or 408, _) or (_, "overloaded_error" or "api_error" or "timeout_error") => Failure.Busy,
        _ => Odd,
    };

    private static Failure Limit(TimeSpan? retryAfter, DateTimeOffset now)
    {
        DateTimeOffset? at = retryAfter is { } wait && wait > TimeSpan.Zero ? now + wait : null;
        var when = retryAfter is not { } w || at is not { } then ? "Try again in a minute."
            : w < TimeSpan.FromSeconds(90) ? $"Try again in {Math.Ceiling(w.TotalSeconds):0} second{(w.TotalSeconds > 1 ? "s" : "")}."
            : $"Try again {Failure.When(then, now)}.";
        return new(BrainState.LimitReached, $"Your API account takes no more requests right now. {when}", Resets: at);
    }

    /// <summary>These are about one request, not about the way to Claude: the icon by the clock shows no trouble.</summary>
    public static bool OfOneRequest(Failure why) => why == Failure.Declined || why == Failure.TooLong || why == Failure.TooSlow || why == Odd;
}
