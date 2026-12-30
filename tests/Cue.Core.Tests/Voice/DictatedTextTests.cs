using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class DictatedTextTests
{
    [Theory]
    [InlineData("Hello there.", "Hello there.")]
    [InlineData("hello there", "Hello there")]
    [InlineData("iPhone cases are in stock.", "iPhone cases are in stock.")]
    [InlineData("", "")]
    [InlineData("...", "")]
    // The marks, however the recogniser writes them.
    [InlineData("Hello there. New line. How are you?", "Hello there.\nHow are you?")]
    [InlineData("hello there new line how are you", "Hello there\nHow are you")]
    [InlineData("Milk, new line, eggs, new line, bread.", "Milk\nEggs\nBread.")]
    [InlineData("Milk newline eggs new-line bread", "Milk\nEggs\nBread")]
    [InlineData("It is done. New paragraph. Thanks for waiting.", "It is done.\n\nThanks for waiting.")]
    [InlineData("First part new line new paragraph second part", "First part\n\n\nSecond part")]
    [InlineData("Done. New line. New line.", "Done.\n\n")]
    [InlineData("Dear Sam, new line, thanks for the notes.", "Dear Sam,\nThanks for the notes.")]
    [InlineData("See you then. New line. Best regards, new line, Alex", "See you then.\nBest regards,\nAlex")]
    // Alone, at the end and at the beginning.
    [InlineData("New line.", "\n")]
    [InlineData("New paragraph", "\n\n")]
    [InlineData("That is all. New line.", "That is all.\n")]
    [InlineData("New line. And one more.", "\nAnd one more.")]
    // The sign of a number is not the mark's.
    [InlineData("Low tonight, new line, -3 degrees.", "Low tonight\n-3 degrees.")]
    [InlineData("Add salt. New line. .5 cups of milk", "Add salt.\n.5 cups of milk")]
    [InlineData("Milk, new line - 5 eggs", "Milk\n5 eggs")]
    // Part of a sentence.
    [InlineData("They opened a new line of shoes.", "They opened a new line of shoes.")]
    [InlineData("They opened a new line.", "They opened a new line.")]
    [InlineData("The new line is fast. New line. Try it.", "The new line is fast.\nTry it.")]
    [InlineData("New line items are in the sheet.", "New line items are in the sheet.")]
    [InlineData("Start a new paragraph there.", "Start a new paragraph there.")]
    [InlineData("Our brand new line manager starts Monday.", "Our brand new line manager starts Monday.")]
    [InlineData("A renew line and new lines stay.", "A renew line and new lines stay.")]
    public void Words_and_marks(string heard, string written) => Assert.Equal(written, DictatedText.From(heard));

    [Theory]
    [InlineData(null, "The rest.", "The rest.")]                        // not known: nothing is guessed
    [InlineData("Hello there.", "How are you?", " How are you?")]
    [InlineData("Hello there. ", "How are you?", "How are you?")]
    [InlineData("Hello there.\n", "How are you?", "How are you?")]
    [InlineData("I think", "That we should go.", " that we should go.")]
    [InlineData("I think ", "That we should go.", "that we should go.")]
    [InlineData("First,", "The keys.", " the keys.")]
    [InlineData("I think", "Priya knows.", " Priya knows.")]           // a name, or anything else that is not surely small
    [InlineData("Then", "I went home.", " I went home.")]
    [InlineData("A heading\n", "The first line.", "The first line.")]
    [InlineData("Subject:", "The plan", " The plan")]
    [InlineData("(", "The plan)", "The plan)")]
    [InlineData("say \"", "Hello there", "Hello there")]               // the beginning or the end of a quote, nobody knows
    [InlineData("say “hi”", "Hello there", " Hello there")]
    [InlineData("well-", "Known", "Known")]
    [InlineData("example.com/", "Pages", "Pages")]
    [InlineData("50%", "More", " More")]
    [InlineData("東京", "Hello there", "Hello there")]
    [InlineData("Hello", "\nHow are you?", "\nHow are you?")]
    [InlineData("Hello", "", "")]
    // An empty field.
    [InlineData("", "Priya Shah.", "Priya Shah")]
    [InlineData("", "Eastgate.", "Eastgate")]
    [InlineData("", "Are you there?", "Are you there?")]
    [InlineData("", "This is a whole sentence.", "This is a whole sentence.")]
    [InlineData("", "At 9 a.m.", "At 9 a.m.")]
    [InlineData("", "Milk.\nEggs.", "Milk.\nEggs.")]
    [InlineData("", "Yes.\n", "Yes.\n")]
    [InlineData("Hello.\n", "Thank you.", "Thank you.")]
    public void The_place_decides_about_space_capital_and_full_stop(string? before, string text, string written) => Assert.Equal(written, DictatedText.Fit(before, text));
}
