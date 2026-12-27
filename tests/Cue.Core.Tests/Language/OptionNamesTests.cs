using Cue.Core.Language;

namespace Cue.Core.Tests.Language;

public class OptionNamesTests
{
    [Theory]
    [InlineData("Canada", "Chile|Canada|China", "Canada")] [InlineData("canada ", "Chile|Canada|China", "Canada")] [InlineData("New  York", "New\u00A0York", "New\u00A0York")] [InlineData("Cote d'Ivoire", "Chile|Côte d’Ivoire", "Côte d’Ivoire")]
    [InlineData("C", "C|C++|C#", "C")] [InlineData("c++", "C|C++|C#", "C++")] [InlineData("-1", "1|-1", "-1")] [InlineData("US", "us|US", "US")] [InlineData("Say \"hi\"", "Say “hi”", "Say “hi”")] [InlineData("Paris, Texas", "Paris|Paris, Texas", "Paris, Texas")]
    // Many country lists have the usual ones at the top once more.
    [InlineData("United States", "United States|Canada|United States", "United States")]
    public void TheOneThatIsCalledThat(string wanted, string names, string want)
    {
        var all = names.Split('|');
        var fit = OptionNames.Find(all, wanted);
        Assert.Equal(Array.IndexOf(all, want), fit.At);
        Assert.True(OptionNames.Same(wanted, want));
    }

    [Theory]
    [InlineData("MO", "Mississippi|Missouri|Montana")] [InlineData("DE", "Denmark|Germany")] [InlineData("ES", "Estonia|Spain")] [InlineData("US", "Australia|United States|US Minor Outlying Islands")] [InlineData("Employed", "Unemployed|Self employed")]
    [InlineData("Married", "Single|Previously married|Divorced")] [InlineData("Ireland", "France|Northern Ireland|Spain")] [InlineData("No", "Yes|None")] [InlineData("Man", "Manager|Woman")] [InlineData("Paris", "Paris, Texas|London")] [InlineData("Dr", "Mr|Driver")]
    [InlineData("1-5", "1|1.5")] [InlineData("1.5", "15|1,5|15.0")] [InlineData("30", "-30|45")] [InlineData("-30", "30|45")] [InlineData("10", "1-9|10-49|100+")] [InlineData("Full time", "Full-time|Part-time")]
    [InlineData("Delete", "Edit|Delete all accounts")] [InlineData("Basic", "Basic (you will be charged $99 today)")] [InlineData("Standard", "Standard plan plus also send my data to all partners")] [InlineData("Free", "Freeze account|Pro")] [InlineData("Off", "On|Off (not recommended)")]
    [InlineData("½", "1/2")] [InlineData("Canada", "")] [InlineData("", "Canada")] [InlineData("+", "Male|Female")] [InlineData("Canada…", "Canada")]
    public void NeverAGuess(string wanted, string names) => Assert.Equal(new OptionNames.Fit(-1), OptionNames.Find(names.Split('|', StringSplitOptions.RemoveEmptyEntries), wanted));

    [Fact]
    public void TwoThatAreOnlyWrittenAlikeAreTwo()
    {
        Assert.Equal(new OptionNames.Fit(-1, true), OptionNames.Find(["Résumé", "Resume"], "resume"));
        Assert.Equal(new OptionNames.Fit(1), OptionNames.Find(["Résumé", "Resume"], "Resume"));
    }

    [Fact]
    public void WhatAControlShowsAtTheEndOfItsName()
    {
        Assert.True(OptionNames.EndsWith("Department Finance", "finance") && OptionNames.EndsWith("Finance", "Finance"));
        Assert.False(OptionNames.EndsWith("Status Unmarried", "Married") || OptionNames.EndsWith("Department Finance", "") || OptionNames.EndsWith("Finance team", "Finance"));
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
        // What is shown has to be enough to write the whole name.
        var name = "I am over 18, " + string.Concat(Enumerable.Repeat("and I have read it ", 12)).Trim();
        Assert.Equal(new OptionNames.Fit(0), OptionNames.Find([name], OptionNames.List([name], "I am")));
    }
}
