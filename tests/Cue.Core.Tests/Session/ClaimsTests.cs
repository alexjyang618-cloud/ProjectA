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
    [InlineData("13 entered, Omar failed.", null)] [InlineData("11 are saved and one was a duplicate.", null)] [InlineData("Room 14 was added for Zoe.", null)] [InlineData("Order 4711 is saved.", null)]
    [InlineData("I entered 11 and Omar has no phone number.", null)] [InlineData("Saved 12 people and 3 notes.", null)] [InlineData("Alle 13 sind eingetragen.", null)] [InlineData("Dana was added to team 9.", null)]
    [InlineData("I entered 7 with a laptop.", null)] [InlineData("I entered 7 who have a laptop.", null)] [InlineData("I entered 7 out of the list.", null)] [InlineData("I entered 7 people so far.", null)]
    [InlineData("The 12 people are entered and saved.", 12)] [InlineData("I've added all 12 people from the list to the form.", 12)]
    public void Only_a_plain_count_is_a_count(string sentence, int? says) => Assert.Equal(says, Claims.Entered(sentence));

    [Theory]
    [InlineData("All 13 people from the roster are saved in the new hire form. The page said 12, but 13 were listed.", "Done. 12 entered. The page said 12, but 13 were listed.")]
    [InlineData("All 13 are in. The last one is Mei Chen.", "Done. 12 entered. The last one is Mei Chen.")]
    [InlineData("All 12 people are saved.", null)]
    // The run that went on had 4 of them.
    [InlineData("I entered 4 people.", null)]
    [InlineData("Nora to Ivan are in. There were 13 on the page.", null)]
    // Something went wrong, or it counts more than one thing: that is worth more than the number.
    [InlineData("All 13 are in. Omar has no phone number on the list.", null)]
    [InlineData("I entered 5 people. Omar has no phone number, so 1 was left out.", null)]
    [InlineData("I entered 5 engineers. I entered 2 designers.", null)]
    [InlineData("All 13 are saved. The 2 people from Berlin are saved with the wrong office.", null)]
    public void The_counted_number_takes_the_place_of_a_wrong_one(string said, string? told) => Assert.Equal(told ?? said, Claims.Put(said, [12, 4], "Done. 12 entered."));
}
