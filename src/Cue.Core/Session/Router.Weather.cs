using System.Text.RegularExpressions;
using Cue.Core.Pc;

namespace Cue.Core.Session;

/// <summary>Plain questions about the weather at home, for today or tomorrow. Another place, another day or "should I" is for Claude.</summary>
public sealed partial class Router
{
    private void AtHome()
    {
        void Asks(string pattern, WeatherWish wish) => When(pattern, (_, _) => Travelling ? null : new Instant([], InstantAct.Weather) { Weather = wish });
        const string is_ = "('s| is|s)", going = "(is it (going to|gonna|supposed to)|will it) rain";
        Asks($"(how{is_}|what{is_}) the weather( like)? today|how{is_} the weather|what{is_} the weather like|(what{is_} )?today's (weather|forecast)|tell me the weather( for today)?|what{is_} the forecast for today", WeatherWish.Today);
        Asks($"(how{is_}|what{is_}) the (weather|forecast)( like| going to be( like)?| gonna be( like)?)? (for )?tomorrow|(what{is_} )?tomorrow's (weather|forecast)|(what|how) will the weather be( like)? tomorrow", WeatherWish.Tomorrow);
        Asks($"{going} today|(do|will) i need an umbrella today", WeatherWish.RainToday);
        Asks($"{going} tomorrow|(do|will) i need an umbrella tomorrow", WeatherWish.RainTomorrow);
        Asks($"how (hot|cold|warm) is it (outside|out)|what{is_} the temperature (outside|out)|what temperature is it outside", WeatherWish.Warm);
    }

    /// <summary>The talk was just about the weather, a journey or another place. Then "tomorrow" may be meant for there.</summary>
    private bool Travelling => recent.All.Any(e => clock.Now - e.At < TimeSpan.FromMinutes(30) && Journey().IsMatch(e.Request));

    [GeneratedRegex(@"^(and|what about|how about)\b|\b(weather|forecast|temperature|rain|snow|trip|travel\w*|fly|flying|flights?|hotels?|airbnb|vacation|holiday|visit\w*|airport|trains? to|drive to|tickets?|itinerary)\b(?!( like)?( today| tomorrow| outside)?[.?!]*$)", RegexOptions.IgnoreCase)] private static partial Regex Journey();
    /// <summary>What the owner told Cue about where they are. Claude reads that, and a rule cannot.</summary>
    [GeneratedRegex(@"\b(weather|live|lives|living|moved|moving|staying|stay|trip|travel\w*|vacation|holiday|visiting|away|home|town|city|abroad|based)\b", RegexOptions.IgnoreCase)] internal static partial Regex Whereabouts();
}
