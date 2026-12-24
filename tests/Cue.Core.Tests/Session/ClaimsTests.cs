using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

/// <summary>A sentence that says how many are in, and all the sentences with a number that do not.</summary>
public class ClaimsTests
{
    [Theory]
    [InlineData("All 13 people from the roster are saved in the new hire form.", 13)]
    [InlineData("All thirteen are in.", 13)]
    [InlineData("I entered 12 people from the list into the form.", 12)]
    [InlineData("I added thirty-two contacts.", 32)]
    [InlineData("All eight people are entered and saved.", 8)]
    // Something else, or a part.
    [InlineData("The page said 12, but 13 were listed.", null)]
    [InlineData("The first five are in.", null)]
    [InlineData("Five are in, 55 to go.", null)]
    [InlineData("3 of 12 were already there.", null)]
    [InlineData("I added the other 22 from the list.", null)]
    [InlineData("I entered everyone in 3 minutes.", null)]
    [InlineData("The appointment on March 12 is saved.", null)]
    [InlineData("I saved it as version 2.", null)]
    [InlineData("All 30 people, rows 2 to 31, are entered.", null)]
    [InlineData("I entered 12 people and 24 phone numbers.", null)]
    [InlineData("12 could not be saved.", null)]
    [InlineData("I entered $13 as the price.", null)]
    [InlineData("Each one is saved.", null)]
    [InlineData("The room M3 is saved.", null)]
    [InlineData("There are 13 people on the list.", null)]
    [InlineData("Everybody is in.", null)]
    public void Only_a_plain_count_is_a_count(string sentence, int? says) => Assert.Equal(says, Claims.Entered(sentence));

    [Theory]
    [InlineData("All 13 people from the roster are saved in the new hire form. The page said 12, but 13 were listed.", "Done. 12 entered.")]
    [InlineData("All 13 are in. Omar has no phone number on the list.", "Done. 12 entered. Omar has no phone number on the list.")]
    [InlineData("All 12 people are saved.", "All 12 people are saved.")]
    // The run that went on had 4 of them.
    [InlineData("I entered 4 people.", "I entered 4 people.")]
    [InlineData("Nora to Ivan are in. There were 13 on the page.", "Nora to Ivan are in. There were 13 on the page.")]
    public void The_counted_number_takes_the_place_of_a_wrong_one(string said, string told) => Assert.Equal(told, Claims.Put(said, [12, 4], "Done. 12 entered."));
}
