using Cue.Core.Language;
using static Cue.Core.Language.WhenText;

namespace Cue.Core.Tests.Language;

public class WhenTextTests
{
    [Theory]
    [InlineData("2026-12-24", "2026-12-24", null)] [InlineData("2026/12/24", "2026-12-24", null)] [InlineData("Dec 24, 2026", "2026-12-24", null)] [InlineData("December 24th, 2026", "2026-12-24", null)] [InlineData("Thursday, December 24, 2026", "2026-12-24", null)]
    [InlineData("24 Dec 2026", "2026-12-24", null)] [InlineData("the 24th", null, null)] [InlineData("1st of March 2027", "2027-03-01", null)] [InlineData("Sept 3 2027", "2027-09-03", null)] [InlineData("24.12.2026", "2026-12-24", null)] [InlineData("12/24/2026", "2026-12-24", null)]
    [InlineData("24/12/2026", "2026-12-24", null)] [InlineData("4/4/2027", "2027-04-04", null)] [InlineData("14:30", null, "14:30")] [InlineData("2:30 pm", null, "14:30")] [InlineData("2:30PM", null, "14:30")] [InlineData("2 p.m.", null, "14:00")] [InlineData("12 am", null, "00:00")]
    [InlineData("12:15 pm", null, "12:15")] [InlineData("09:05:00", null, "09:05")] [InlineData("2026-12-24 14:30", "2026-12-24", "14:30")] [InlineData("2026-12-24T14:30", "2026-12-24", "14:30")] [InlineData("Dec 24, 2026 at 2 pm", "2026-12-24", "14:00")]
    public void Read_(string text, string? date, string? time)
    {
        var got = Read(text);
        if (date is null && time is null) { Assert.Null(got); return; }
        Assert.Equal((date, time), (got?.Date?.ToString("yyyy-MM-dd"), got?.Time?.ToString("HH:mm")));
    }

    [Theory]
    [InlineData("03/04/2027")] [InlineData("Dec 24")] [InlineData("24/12/26")] [InlineData("2026-02-30")] [InlineData("tomorrow")] [InlineData("25:00")] [InlineData("14:75")] [InlineData("13 pm")] [InlineData("0 am")] [InlineData("12")] [InlineData("")] [InlineData("99:99:99 pm")]
    public void Unclear(string text) => Assert.Null(Read(text));

    [Fact]
    public void SecondsAreNotLost()
    {
        Assert.Equal(new TimeOnly(14, 30, 45), Read("14:30:45")?.Time);
        Assert.Equal((new DateOnly(2026, 12, 24), new TimeOnly(14, 30, 45)), Read("2026-12-24T14:30:45"));
        Assert.Equal(new TimeOnly(14, 30, 45), Read("2:30:45 pm")?.Time);
        Assert.Equal(new TimeOnly(14, 30), Read("14:30:00.000")?.Time);
        Assert.Null(Read("14:30:45.5"));
        Assert.Null(Read("14:30:75"));
        Assert.Equal("45", Keys(Part.Second, default, new(14, 30, 45), false));
        Assert.Equal("14:30:45", Shown([("Hours", "14"), ("Minutes", "30"), ("Seconds", "45")]));
    }

    [Fact]
    public void TheOrderOfTheFieldDecides()
    {
        Assert.Equal(new DateOnly(2027, 3, 4), Read("03/04/2027", MonthFirst([Part.Month, Part.Day, Part.Year]))?.Date);
        Assert.Equal(new DateOnly(2027, 4, 3), Read("03/04/2027", MonthFirst([Part.Day, Part.Month, Part.Year, Part.Hour, Part.Minute]))?.Date);
        Assert.Null(Read("03/04/2027", MonthFirst([Part.Year, Part.Month, Part.Day])));
        // What can only be one day stays that day.
        Assert.Equal(new DateOnly(2026, 12, 24), Read("24/12/2026", true)?.Date);
        Assert.Equal(new DateOnly(2026, 12, 24), Read("12/24/2026", false)?.Date);
        Assert.Null(Read("13/14/2027", true));
    }

    [Fact]
    public void ThePartsByNameAndByNumber()
    {
        Assert.Equal([Part.Month, Part.Day, Part.Year], Kinds([("Month Start date", 12), ("Day Start date", 31), ("Year Start date", 275760)])!);
        Assert.Equal([Part.Day, Part.Month, Part.Year], Kinds([("Dag", 31), ("Maand", 12), ("Jaar", 275760)])!);
        Assert.Equal([Part.Hour, Part.Minute, Part.HalfDay], Kinds([("Hours", 0), ("Minutes", 0), ("AM/PM", 0)])!);
        Assert.Equal([Part.Hour, Part.Minute], Kinds([("Uur", 23), ("Minuut", 59)])!);
        Assert.Equal([Part.Month, Part.Day, Part.Year, Part.Hour, Part.Minute, Part.HalfDay], Kinds([("a", 12), ("b", 31), ("c", 275760), ("d", 12), ("e", 59), ("f", 1)])!);
        Assert.Null(Kinds([("Rooms", 9), ("Guests", 12)]));
        Assert.Null(Kinds([("Width", 0), ("Height", 0)]));
        Assert.Null(Kinds([("Month", 12), ("Year", 275760)]));
    }

    [Fact]
    public void WhatGoesIntoThePartsAndWhatTheyShow()
    {
        var (date, night) = (new DateOnly(2027, 3, 9), new TimeOnly(0, 5));
        Assert.Equal(["2027", "03", "09", "12", "05", "a"], ((Part[])[Part.Year, Part.Month, Part.Day, Part.Hour, Part.Minute, Part.HalfDay]).Select(p => Keys(p, date, night, true)));
        Assert.Equal(["02", "14", "p"], [Keys(Part.Hour, date, new(14, 0), true), Keys(Part.Hour, date, new(14, 0), false), Keys(Part.HalfDay, date, new(14, 0), true)]);
        Assert.True(Holds("03", "03") && Holds("3", "03") && Holds("PM", "p") && Holds("00", "00") && !Holds("0", "00") && !Holds("AM", "p") && !Holds("", "03") && !Holds("270304", "2027"));
        Assert.Equal("2027-03-09", Shown([("Month Start", "03"), ("Day Start", "09"), ("Year Start", "2027")]));
        Assert.Equal("14:45", Shown([("Hours", "02"), ("Minutes", "45"), ("AM/PM", "PM")]));
        Assert.Equal("2027-03-09 00:05", Shown([("Month", "03"), ("Day", "09"), ("Year", "2027"), ("Hours", "12"), ("Minutes", "05"), ("AM/PM", "AM")]));
        Assert.Equal("03 -- --", Shown([("Month", "03"), ("Day", "0"), ("Year", "0")]));
        Assert.Equal("09 03 2027", Shown([("Dag", "09"), ("Maand", "03"), ("Jaar", "2027")]));
        Assert.Equal("", Shown([("Month", "0"), ("Day", "0"), ("Year", "0")]));
    }
}
