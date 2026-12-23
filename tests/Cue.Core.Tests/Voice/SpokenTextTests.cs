using Cue.Core.Voice;

namespace Cue.Core.Tests.Voice;

public class SpokenTextTests
{
    [Theory]
    [InlineData("Opening Spotify", "Opening Spotify.")]
    [InlineData("Volume is at 40%.", "Volume is at forty percent.")]
    [InlineData("You have 212 GB free of 1 TB.", "You have two hundred twelve gigabytes free of one terabyte.")]
    [InlineData("It is 72°F and sunny, with a high of 80°.", "It is seventy-two degrees and sunny, with a high of eighty degrees.")]
    [InlineData("-3 °C tonight", "minus three degrees Celsius tonight.")]
    [InlineData("Rain from 3:30 PM to 5 PM.", "Rain from three thirty P M to five P M.")]
    [InlineData("The meeting is at 9:05.", "The meeting is at nine oh five.")]
    [InlineData("Alarm set for 7:00 am", "Alarm set for seven A M.")]
    [InlineData("That is $3.50, not $1.", "That is three dollars and fifty cents, not one dollar.")]
    [InlineData("They raised $2.5M last year.", "They raised two point five million dollars last year.")]
    [InlineData("It costs £1,299.99.", "It costs one thousand two hundred ninety-nine pounds and ninety-nine pence.")]
    [InlineData("Due 2026-12-24.", "Due December twenty-fourth, twenty twenty-six.")]
    [InlineData("On June 5 at noon", "On June fifth at noon.")]
    [InlineData("I found 3 files, the newest is from 2025.", "I found three files, the newest is from twenty twenty-five.")]
    [InlineData("There are 2025 files here.", "There are two thousand twenty-five files here.")]
    [InlineData("Version 2.0.4 is out", "Version two point zero point four is out.")]
    [InlineData("It is 5-10 miles away.", "It is five to ten miles away.")]
    [InlineData("The 3rd of 12 steps", "The third of twelve steps.")]
    [InlineData("Read more at https://www.example.com/a/b?c=1.", "Read more at example dot com.")]
    [InlineData("Mail sam.lee@example.org today", "Mail sam dot lee at example dot org today.")]
    [InlineData("I opened C:\\Users\\sam\\Documents\\tax report.pdf.", "I opened tax report P D F.")]
    [InlineData("**Done.** I saved `notes.txt`.", "Done. I saved notes text file.")]
    [InlineData("Milk & eggs, e.g. brown ones", "Milk and eggs, for example, brown ones.")]
    [InlineData("All set 🎉", "All set.")]
    [InlineData("- One\n- Two", "One. Two.")]
    [InlineData("1. First thing\n2. Second thing", "First thing. Second thing.")]
    [InlineData("Press F5 (or Ctrl+R).", "Press F five, or Control R.")]
    [InlineData("See [the guide](https://x.y/z) for more", "See the guide for more.")]
    [InlineData("Call 555-123-4567 now", "Call five five five, one two three, four five six seven now.")]
    [InlineData("Wind 12 mph, gusts to 1,250 m", "Wind twelve miles per hour, gusts to one thousand two hundred fifty meters.")]
    [InlineData("I woke at 5 in the morning", "I woke at five in the morning.")]
    [InlineData("Is it ready?", "Is it ready?")]
    [InlineData("Dr. Smith vs. Mr. Jones", "Doctor Smith versus Mister Jones.")]
    [InlineData("🎉", "")]
    [InlineData("", "")]
    public void Reads_naturally(string written, string spoken) => Assert.Equal(spoken, SpokenText.For(written));

    [Theory]
    [InlineData(0, "zero")]
    [InlineData(13, "thirteen")]
    [InlineData(80, "eighty")]
    [InlineData(105, "one hundred five")]
    [InlineData(1_000_000, "one million")]
    [InlineData(1_234_567, "one million two hundred thirty-four thousand five hundred sixty-seven")]
    [InlineData(-42, "minus forty-two")]
    public void Whole_numbers(long n, string words) => Assert.Equal(words, NumberWords.Whole(n));

    [Theory]
    [InlineData(1984, "nineteen eighty-four")]
    [InlineData(1900, "nineteen hundred")]
    [InlineData(2000, "two thousand")]
    [InlineData(2005, "two thousand five")]
    [InlineData(2026, "twenty twenty-six")]
    [InlineData(1805, "eighteen oh five")]
    public void Years(int y, string words) => Assert.Equal(words, NumberWords.Year(y));

    [Theory]
    [InlineData(1, "first")]
    [InlineData(12, "twelfth")]
    [InlineData(20, "twentieth")]
    [InlineData(31, "thirty-first")]
    [InlineData(100, "one hundredth")]
    public void Ordinals(long n, string words) => Assert.Equal(words, NumberWords.Ordinal(n));

    [Fact]
    public void The_first_piece_is_short_and_nothing_is_lost()
    {
        var text = SpokenText.For("Your laptop has 212 GB free, which is about half, so there is no need to clean up yet. The biggest folder is Videos with 90 GB. Yes. Do you want me to list what is in there, sorted by size, or leave it?");
        var pieces = SpokenText.Pieces(text);
        Assert.True(pieces[0].Length <= 75, pieces[0]);
        Assert.All(pieces, p => Assert.True(p.Length <= 275));
        Assert.Equal(text, string.Join(' ', pieces));
    }

    [Fact]
    public void Text_without_any_pause_is_still_cut()
    {
        var pieces = SpokenText.Pieces(string.Join(' ', Enumerable.Repeat("word", 200)));
        Assert.True(pieces.Count > 3);
        Assert.All(pieces, p => Assert.True(p.Length <= 275));
    }

    [Theory]
    [InlineData("a.")]
    [InlineData("((((")]
    [InlineData("%%% $$$ ### ***")]
    [InlineData("99999999999999999999999999 items")]
    [InlineData("1.2.3.4.5.6 :: 77:88:99")]
    [InlineData("\\\\server\\share\\")]
    public void Odd_text_never_throws(string text) => Assert.NotNull(SpokenText.For(text));
}
