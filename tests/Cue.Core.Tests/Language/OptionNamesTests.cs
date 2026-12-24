using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

public class OptionNamesTests
{
    [Theory]
    [InlineData("Canada", "Chile|Canada|China", "Canada")] [InlineData("canada ", "Chile|Canada|China", "Canada")] [InlineData("Cote d'Ivoire", "Chile|Côte d’Ivoire", "Côte d’Ivoire")] [InlineData("Full time", "Full-time|Part-time", "Full-time")]
    [InlineData("Fin", "Design|Finance", "Finance")] [InlineData("Java", "JavaScript|Java 17", "Java 17")] [InlineData("Lisbon", "Faro, Portugal|Office Lisbon", "Office Lisbon")] [InlineData("C", "C|C++|C#", "C")] [InlineData("c++", "C|C++|C#", "C++")]
    [InlineData("-1", "1|-1", "-1")] [InlineData("10", "1-9|10-49|100+", "10-49")] [InlineData("us", "US|us", "us")] [InlineData("Delete", "Edit|Delete", "Delete")]
    public void TheOneThatIsMeant(string wanted, string names, string want)
    {
        var all = names.Split('|');
        var fit = OptionNames.Find(all, wanted);
        Assert.Equal(want, fit.At < 0 ? null : all[fit.At]);
        Assert.Equal(OptionNames.Same(wanted, want), fit.Exact);
    }

    [Theory]
    [InlineData("USA", "United Kingdom|United States", false)] [InlineData("United", "United Kingdom|United States", true)] [InlineData("Georgia", "Georgia|Georgia", true)] [InlineData("10", "5|100|200", false)] [InlineData("M", "Male|Female", false)]
    [InlineData("Married", "Single|Not married", false)] [InlineData("Canada", "", false)] [InlineData("+", "Male|Female", false)]
    // What the longer name does was not asked about.
    [InlineData("Move", "Edit|Move to Trash", false)] [InlineData("All", "None|Delete all", false)] [InlineData("Of", "On|Off", false)] [InlineData("tool", "readme.txt|tool-setup.exe", false)] [InlineData("Continue", "Continue and pay $5", false)]
    public void NeverAGuess(string wanted, string names, bool several)
    {
        var fit = OptionNames.Find(names.Split('|', StringSplitOptions.RemoveEmptyEntries), wanted);
        Assert.Equal(new OptionNames.Fit(-1, false, several), fit);
    }

    [Fact]
    public void OfALongListTheOnesThatLookAlike()
    {
        var names = Enumerable.Range(0, 200).Select(i => $"{(char)('A' + i % 26)}land {i}").Append("United States").Append("United\nStates").ToList();
        var list = OptionNames.List(names, "USA").Split('\n');
        Assert.Contains("United States", list);
        Assert.Contains("Uland 20", list);
        Assert.Equal(OptionNames.Most + 1, list.Length);
        Assert.Equal("(and 161 more)", list[^1]);
        Assert.Equal("Chile\nCanada", OptionNames.List(["Chile", " Canada ", "", "Chile"], "USA"));
    }
}
