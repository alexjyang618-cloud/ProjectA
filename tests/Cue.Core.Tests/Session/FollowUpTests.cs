using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>
/// The two lists are the balance: words that go on from an earlier job, and requests that stand on their own and must not pay for one.
/// Right after much work any words get the job (<see cref="RecentTalk.For"/>), so "change it to active" need not be in the first.
/// A new word in <see cref="FollowUp"/> needs a row in the first, and must leave the second as it is.
/// </summary>
public class FollowUpTests
{
    [Theory]
    [InlineData("also set the status to active for each of them")]
    [InlineData("now email that to Sam")]
    [InlineData("add one more, Acme, Texas, net 30")]
    [InlineData("add two more like it")]
    [InlineData("do the same with the second sheet")]
    [InlineData("send the same to Mia")]
    [InlineData("no, use the work address instead")]
    [InlineData("how many did you enter and which was the last one")]
    [InlineData("which ones failed")]
    [InlineData("did any of the rows get skipped?")]
    [InlineData("what's left")]
    [InlineData("is there anything left?")]
    [InlineData("was anyone missed")]
    [InlineData("how many are left")]
    [InlineData("do the other sheet as well")]
    [InlineData("keep going but skip Texas")]
    [InlineData("okay, now do the rest")]
    [InlineData("great, then put them into the calendar")]
    [InlineData("undo that")]
    [InlineData("send Priya that list too")]
    [InlineData("put that in the notes")]
    [InlineData("tell Mia as well")]
    [InlineData("you missed the phone numbers")]
    [InlineData("what have you done so far")]
    [InlineData("try again")]
    [InlineData("resume where you stopped")]
    [InlineData("oh no, I meant the other Sam")]
    [InlineData("sort those by state")]
    [InlineData("open both")]
    [InlineData("you forgot Texas")]
    [InlineData("Eastgate is missing")]
    [InlineData("you left out the phone numbers")]
    [InlineData("how many were there")]
    [InlineData("why did it stop")]
    [InlineData("why did you stop there")]
    [InlineData("keep going with the vendors")]
    [InlineData("send it again")]
    public void These_go_on_from_a_job(string words) => Assert.True(FollowUp.Matches(words));

    // Every request of the evals that is not a follow-up, and some that hold one of its words with another meaning.
    private static readonly string[] Alone =
    [
        "add lunch with Anna tomorrow at noon", "add milk to the list", "add only the engineers from this list to the new hire form", "add taxi for a hundred and twenty", "am I free tomorrow afternoon", "and that's a wrap",
        "archive all the newsletters", "ask Sam Ortiz if he wants to grab lunch tomorrow", "bookmark this page", "buy the laptop pro", "call my mom", "change the hotel to seventeen hundred", "click next",
        "close all the other tabs", "close everything except the browser", "close spotify and slack", "connect my headphones", "dark mode please and volume twenty", "delete the dentist appointment",
        "delete the email from the gym", "delete the old draft of my thesis", "did Priya say where the meeting is", "did the lakers win last night", "do I need an umbrella tomorrow",
        "everything on the screen is too small, make it bigger", "fill in my name Alex Kim here", "fill in this form with my details",
        "fill this in with my name Alex Kim and alex at example dot com, I love chess, and no newsletter please", "find my lease", "fix the spelling", "forward this to priya", "get rid of this window",
        "go to the tab with the laptops", "how do I take a screenshot of just one part of the screen", "how do you say where is the train station in french", "how hot does the oven need to be",
        "how long does the battery of the Aero last", "how many days are left until my flight", "how much battery do I have left", "how much is the laptop pro", "how much more is the hotel than the flights",
        "how much space is left on my disk", "how much tax did I pay last year", "how much would the sea walls cost according to this", "I can't hear anything", "is this email real or a scam",
        "jot down that the gift for mom should be a scarf", "like this song", "log me in, my password is swordfish", "look up how much a kilo of saffron costs and add it to my notes", "make a folder called receipts here",
        "make the screen a bit darker and switch to light mode", "make this shorter", "message sam that the file is ready", "move the boarding pass to my documents", "move the design review to four",
        "open my tax return from 2025", "open my thesis scene", "open notepad and write see you on monday", "open photoshop", "open spotify", "open the last thing I downloaded", "open visual studio coat",
        "open wikipedia in a new tab and look up alan turing", "place the order", "play bohemian rhapsody", "play my focus playlist", "put everyone on this list into the new hire form",
        "put everyone on this list into the new hire form in the next tab", "put my notes on the left and the browser on the right", "put the cheapest one in my cart", "put the lightest one in the cart",
        "put the total under the costs", "put this in my calendar", "read this page and register me, my name is Alex Kim", "read this page, how hot does the oven need to be", "read this to me",
        "remember that my sister's name is Anna", "remind me every weekday at nine to stretch", "remind me to check in the day before my flight", "remind me tomorrow at nine to call the bank",
        "rename the old draft to first attempt", "reply politely that I'm not interested", "reply that I'll be there at six", "reply that I'll come", "reply to Priya that Thursday works for me",
        "right an email to priya saying the numbers will be ready on monday", "save the file", "save this as deep work", "search youtube for lo-fi beats", "search youtube for piano covers and play the second one",
        "set a timer for ten minutes", "set an alarm for six thirty tomorrow morning", "set me up for laptop shopping, the shop on the left and reviews on the right", "set the volume to forty", "show me the photo of the cat",
        "skip this song and turn it down a bit", "snap this to the left", "start my running playlist and set the volume to thirty", "sum up my thesis in three bullet points", "sum up this email", "sum up this page",
        "switch off the wi-fi", "take coffee off the list", "take me back to the shop", "tell him I can't come tonight", "tell Mia I'm running ten minutes late", "the screen is way too bright", "translate this to spanish",
        "turn bluetooth off", "turn off the living room lights", "turn this into a bullet list", "what did I copy", "what did Mia want", "what do these costs add up to", "what do they want from me", "what does this error mean",
        "what does this mean", "what does this say", "what gate does my flight leave from, I downloaded the boarding pass", "what is this article about", "what song is this", "what time does my flight leave",
        "what's 15 percent of 80", "what's my next meeting", "what's the average of these", "what's the best pizza place in boston right now", "what's the capital of australia and what time is it there",
        "what's this song and turn the music off please", "when is the fair", "which of these would be best for editing videos", "which one costs the most", "who wrote pride and prejudice", "why is my computer so slow",
        "wish everyone in general happy holidays", "write a one sentence summary of this into my notes", "write an email to anna at example dot com that the report will be late, but don't send it yet",
        "write an outline for an essay about the french revolution", "write my sister an email that I got home safe", "yeah so I told him we'd see about that",
        "put Chrome on the left", "how much time is left on my timer", "how much battery is left", "find my resume", "open my resume and make it shorter", "any missed calls today", "why did the update fail",
        "now play some jazz", "play some jazz now", "also what's the weather", "actually what's the weather", "sorry, what time is it", "how do I undo a commit", "what's another word for happy", "what time do they close", "who are they",
        "wake me up again at seven", "find the mail I sent earlier", "what did they decide earlier", "finish my essay", "any more mails from Sam", "but first open spotify", "then open mail", "next slide", "did you know who won the match",
        "I forgot my password", "how many people live in Peru", "and eggs", "actually make it Friday", "add Eastgate, Utah", "change it to active", "fix the last entry", "the third one should be Ohio", "send it to Mia", "mark her as paid",
        "email Sam that I'm late", "what's the weather tomorrow", "volume 30", "resume the music", "start a new list", "delete the last paragraph", "who won yesterday", "remind me at five to call the bank",
    ];

    /// <summary>These are taken for one and are none. That costs about 200 tokens, and only when there was a job in the last hour.</summary>
    private static readonly string[] Taken = ["yeah so I told him we'd see about that"];

    [Fact]
    public void These_stand_on_their_own() => Assert.Equal(Taken, Alone.Where(FollowUp.Matches));

    [Theory]
    [InlineData("keep going", "")]
    [InlineData("Keep going.", "")]
    [InlineData("okay, keep going please", "")]
    [InlineData("yes, keep going", "")]
    [InlineData("continue", "")]
    [InlineData("go on", "")]
    [InlineData("carry on now", "")]
    [InlineData("continue with it", "")]
    [InlineData("continue the job", "")]
    [InlineData("finish it", "")]
    [InlineData("finish the job", "")]
    [InlineData("finish the rest", "")]
    [InlineData("now do the rest", "")]
    [InlineData("pick up where you left off", "")]
    [InlineData("resume where you stopped", "")]
    [InlineData("keep on going", "")]
    [InlineData("can you keep going", "")]
    [InlineData("keep going with the vendors", "with the vendors")]
    [InlineData("keep going but skip Texas", "but skip texas")]
    [InlineData("keep going, but only the ones from Ohio", "but only the ones from ohio")]
    [InlineData("do the rest without the phone numbers", "without the phone numbers")]
    public void These_mean_the_job_that_stopped(string words, string more) => Assert.Equal((true, more), (FollowUp.GoOn(words, out var m), m));

    [Theory]
    [InlineData("put everyone on this list into the new hire form in the next tab", "Put everyone on this list into the new hire form in the next tab.", true)]
    [InlineData("okay, put everyone on this list into the new hire form", "put everyone on this list into the new hire form please", true)]
    [InlineData("now put everyone on this list into the new hire form", "put everyone on this list into the new hire form", true)]
    [InlineData("enter the vendors from the second sheet", "enter the vendors from the first sheet", false)]
    [InlineData("add milk to the list", "add eggs to the list", false)]
    [InlineData("also set them all to active", "put everyone on this list into the new hire form", false)]
    [InlineData("how many did you enter", "how many did you enter", false)]
    [InlineData("add one more", "add one more", false)]
    [InlineData("do the vendors on this page", "do the vendors on this page", true)]
    [InlineData("do you have everyone on this list", "do you have everyone on this list", false)]
    [InlineData("can you put everyone on this list into the form", "can you put everyone on this list into the form", true)]
    [InlineData("could you put everyone on this list into the form please", "put everyone on this list into the form", true)]
    [InlineData("put them all into the form", "put them all into the form", true)]
    [InlineData("take the people on this list and put them into the form", "take the people on this list and put them into the form", true)]
    [InlineData("enter those people", "enter those people", true)]
    [InlineData("enter both lists into the form", "enter both lists into the form", true)]
    [InlineData("do that again", "do that again", false)]
    [InlineData("now do the next one", "now do the next one", false)]
    [InlineData("put them in as well", "put them in as well", false)]
    [InlineData("do the same with the next sheet", "do the same with the next sheet", false)]
    [InlineData("did everyone on this list get into the form?", "did everyone on this list get into the form", false)]
    public void The_same_order_once_more(string words, string before, bool same) => Assert.Equal(same, FollowUp.Repeats(words, before));

    [Theory]
    [InlineData("put everyone on this list into the new hire form in the next tab", true)]
    [InlineData("take the people on this list and put them into the form", true)]
    [InlineData("can you enter every vendor from my notes into the tracker", true)]
    [InlineData("add all the names from this sheet to the form", true)]
    [InlineData("put everyone else on this list into the form as well", false)]
    [InlineData("put them all into the form", false)]
    [InlineData("add all the missing ones to the form", false)]
    [InlineData("enter everyone starting from number 9 into the form", false)]
    [InlineData("enter everyone starting at Omar into the form", false)]
    [InlineData("enter everyone from number 9 on into the form", false)]
    [InlineData("enter everyone after Omar into the form", false)]
    [InlineData("add everyone who is not in yet to the form", false)]
    [InlineData("add everyone not yet in to the form", false)]
    [InlineData("enter the people who failed into the form", false)]
    [InlineData("add the phone numbers for all the people in the form", false)]
    [InlineData("add everyone from the second half of the list to the form", false)]
    [InlineData("enter the rest of them into the form", false)]
    [InlineData("enter all the people I skipped into the form", false)]
    [InlineData("enter everyone you left out into the form", false)]
    [InlineData("put everyone on this list into the form again but with the right office", false)]
    [InlineData("put everyone on this list into the badge form", true)]
    [InlineData("put all the people from this list in the form one after the other", false)]
    [InlineData("put everyone on this list into the form one after another", false)]
    [InlineData("enter every person on the list into the form, one by one", true)]
    [InlineData("also put everyone on this list into the form", false)]
    [InlineData("put the others on this list into the form", false)]
    [InlineData("add one more to the form: Zoe Park", false)]
    [InlineData("now do the rest", false)]
    [InlineData("add milk to the list", false)]
    [InlineData("did everyone on this list get into the form", false)]
    public void A_complete_order_for_a_list_is_a_new_one(string words, bool list) => Assert.Equal(list, FollowUp.NewList(words));

    [Theory]
    [InlineData("put everyone on this list into the badge form", "put everyone on this list into the new hire form", true)]
    [InlineData("enter everyone on the list into the payroll system", "put everyone on this list into the new hire form in the next tab", true)]
    [InlineData("put everyone into the hiring form", "put everyone on this list into the new hire form", false)]
    [InlineData("put everyone on this list into the form", "put everyone on this list into the new hire form", false)]
    [InlineData("put everyone on this list into the new hire form in the next tab", "put everyone on this list into the new hire form", false)]
    [InlineData("enter all the vendors from my notes", "enter all the vendors from my notes into the vendor form", false)]
    public void Another_place(string words, string before, bool other) => Assert.Equal(other, FollowUp.OtherPlace(words, before));

    [Theory]
    [InlineData("add one more: Zoe Park", true)]
    [InlineData("one more: Zoe Park", true)]
    [InlineData("could you add another one: Zoe Park", true)]
    [InlineData("now do the rest", true)]
    [InlineData("enter the others too", true)]
    [InlineData("do the same with the second sheet", true)]
    [InlineData("add three more", true)]
    [InlineData("write them a thank you mail", false)]
    [InlineData("close both windows", false)]
    [InlineData("close the others", false)]
    [InlineData("play some more music", false)]
    [InlineData("play one more song", false)]
    [InlineData("send the same to Mia", false)]
    [InlineData("play that song again", false)]
    public void These_ask_for_more_items(string words, bool more) => Assert.Equal(more, FollowUp.MoreItems(words));

    [Theory]
    [InlineData("I already entered all five two minutes ago.", true)]
    [InlineData("They are already in, so I didn't add them again.", true)]
    [InlineData("I didn't repeat it, to avoid duplicates.", true)]
    [InlineData("All five were saved earlier.", true)]
    [InlineData("The wifi is already off.", false)]
    [InlineData("Snow before the dawn.", false)]
    [InlineData("That was two minutes ago.", false)]
    public void These_answers_rest_on_an_earlier_job(string said, bool rests) => Assert.Equal(rests, FollowUp.Rests(said));

    [Theory]
    [InlineData("resume")]
    [InlineData("resume the music")]
    [InlineData("continue playing")]
    [InlineData("continue to checkout")]
    [InlineData("click continue")]
    [InlineData("go on and tell me a joke")]
    [InlineData("go on YouTube")]
    [InlineData("continue with the next mail")]
    [InlineData("finish the letter to Sam")]
    [InlineData("finish")]
    [InlineData("the rest is fine")]
    [InlineData("keep the window open")]
    [InlineData("keep going down")]
    [InlineData("okay")]
    public void These_do_not(string words) => Assert.False(FollowUp.GoOn(words, out _));
}
