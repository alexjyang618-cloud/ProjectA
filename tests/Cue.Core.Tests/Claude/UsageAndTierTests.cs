using Cue.Core.Claude;

namespace Cue.Core.Tests.Claude;

public sealed class UsageAndTierTests : IDisposable
{
    private sealed class Clock : IClock { public DateTime Now { get; set; } = new(2026, 12, 23, 23, 50, 0, DateTimeKind.Local); }

    private readonly DataFolders folders;
    private readonly Clock clock = new();
    private readonly UsageLedger ledger;
    private Settings settings = new();

    public UsageAndTierTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "cue-tests", Guid.NewGuid().ToString("N"));
        folders = new(Path.Combine(root, "r"), Path.Combine(root, "l"));
        ledger = new(folders, clock);
    }

    public void Dispose() { try { Directory.Delete(Path.GetDirectoryName(folders.Local)!, true); } catch (DirectoryNotFoundException) { } }

    private static TurnUsage Use(double dollars, double first = 500, string model = "haiku") => new(model, 10, 100, 20, 30, dollars, first, first + 300);

    [Fact]
    public void Days_add_up_by_model_and_tier_and_survive_a_restart()
    {
        ledger.Add(Tier.Quick, Use(0.001, 400), true);
        ledger.Add(Tier.Quick, Use(0.002, 900), false);
        ledger.Add(Tier.Quick, Use(0.003, 500), true);
        ledger.Add(Tier.Smart, Use(0.02, 700, "sonnet"), true);
        var day = ledger.Today;
        Assert.Equal((3, 4), (day.Requests, day.Turns));
        Assert.Equal(0.026, day.Dollars, 9);
        Assert.Equal(500, day.Lines[0].FirstTextMs);
        Assert.Equal((30, 300, 60, 90, 480), (day.Lines[0].Input, day.Lines[0].CacheRead, day.Lines[0].CacheWrite, day.Lines[0].Output, day.Lines[0].Tokens));
        Assert.Equal("Today: 3 requests, 0.6 s to the first word, about $0.03 at API prices. Your plan is not billed this.", ledger.Summary());
        ledger.Flush();
        Assert.Empty(Directory.GetFiles(folders.Local, "*.tmp"));

        clock.Now = clock.Now.AddMinutes(20);
        var again = new UsageLedger(folders, clock);
        Assert.Equal(0, again.Today.Requests);
        Assert.Equal("Nothing used today.", again.Summary());
        Assert.Equal(day.Lines, again.Days().Single().Lines);
        Assert.Equal((3, 0.026), (again.Total(7).Requests, Math.Round(again.Total(7).Dollars, 9)));
    }

    [Fact]
    public void Sixty_days_are_kept_and_a_broken_file_is_no_trouble()
    {
        for (var i = 0; i < 70; i++) { ledger.Add(Tier.Quick, Use(0.001), true); clock.Now = clock.Now.AddDays(1); }
        ledger.Add(Tier.Quick, Use(0.001), true);
        Assert.Equal(60, ledger.Days().Count);
        Assert.Equal(DateOnly.FromDateTime(clock.Now), ledger.Days()[0].Day);
        ledger.Flush();
        File.WriteAllText(Path.Combine(folders.Local, "usage.json"), "{ broken");
        Assert.Empty(new UsageLedger(folders, clock).Days());
    }

    [Fact]
    public void Adding_from_many_threads_loses_nothing()
    {
        Parallel.For(0, 2000, i => ledger.Add((Tier)(i % 3), Use(0.001, i + 1, "m" + i % 2), true));
        Assert.Equal(2000, ledger.Today.Requests);
        Assert.Equal(2.0, ledger.Today.Dollars, 6);
    }

    [Fact]
    public void The_soft_limit_holds_until_midnight()
    {
        var policy = new TierPolicy(() => settings, ledger);
        const string hard = "compare these two laptops for me";
        Assert.Equal(Tier.Smart, policy.Start(hard, ScreenState.None));
        ledger.Add(Tier.Deep, Use(3.2), true);
        Assert.True(ledger.OverSoftLimit(3));
        Assert.False(ledger.OverSoftLimit(0));
        Assert.Equal(Tier.Quick, policy.Start(hard, ScreenState.None));
        Assert.Null(policy.Escalate(Tier.Quick));
        clock.Now = clock.Now.AddMinutes(15);
        Assert.Equal(Tier.Smart, policy.Start(hard, ScreenState.None));
        Assert.Equal(Tier.Smart, policy.Escalate(Tier.Quick));
    }

    [Fact]
    public void Power_and_the_plan_decide_too()
    {
        var policy = new TierPolicy(() => settings, ledger);
        const string easy = "open spotify", hard = "compare these two laptops for me", most = "think hard about how to answer this letter";
        Assert.Equal((Tier.Quick, Tier.Smart, Tier.Deep), (policy.Start(easy, ScreenState.None), policy.Start(hard, ScreenState.None), policy.Start(most, ScreenState.None)));
        Assert.Equal((Tier.Smart, Tier.Deep, null), (policy.Escalate(Tier.Quick), policy.Escalate(Tier.Smart), policy.Escalate(Tier.Deep)));

        settings = settings with { Power = "saver" };
        Assert.Equal((Tier.Quick, Tier.Quick), (policy.Start(hard, ScreenState.None), policy.Start(most, ScreenState.None)));
        Assert.Null(policy.Escalate(Tier.Quick));

        settings = settings with { Power = "best" };
        Assert.Equal((Tier.Smart, Tier.Deep), (policy.Start(easy, ScreenState.None), policy.Start(most, ScreenState.None)));

        var later = new DateTimeOffset(clock.Now).AddHours(2);
        settings = settings with { Power = "auto" };
        ledger.NoteLimit(Tier.Deep, later);
        Assert.Equal(Tier.Smart, policy.Start(most, ScreenState.None));
        Assert.Null(policy.Escalate(Tier.Smart));
        ledger.NotePlan([new("five_hour", 0.95, later)]);
        Assert.Equal(Tier.Quick, policy.Start(hard, ScreenState.None));
        // A list that goes into a form keeps the stronger model all the same: a wrong box saved in silence costs more than the plan.
        const string list = "put everyone on this list into the new hire form";
        Assert.Equal(Tier.Smart, policy.Start(list, ScreenState.None));
        // So does what is deleted: the wrong row is gone, and nobody saw it go.
        Assert.Equal(Tier.Smart, policy.Start("delete this one please", ScreenState.None));
        // And so does such a job that is already running, when its conversation starts over.
        Assert.Equal((Tier.Smart, Tier.Quick), (policy.GoOn(Tier.Smart), policy.GoOn(Tier.Quick)));
        // Saver is the owner's own word, and it holds for lists too.
        settings = settings with { Power = "saver" };
        Assert.Equal((Tier.Quick, Tier.Quick), (policy.Start(list, ScreenState.None), policy.GoOn(Tier.Smart)));
        settings = settings with { Power = "best" };
        Assert.Equal((Tier.Smart, Tier.Smart), (policy.GoOn(Tier.Smart), policy.GoOn(Tier.Deep)));
        settings = settings with { Power = "auto" };
        clock.Now = clock.Now.AddHours(3);
        Assert.Empty(ledger.Plan);
        Assert.Equal((Tier.Quick, Tier.Smart, Tier.Deep), (policy.GoOn(Tier.Quick), policy.GoOn(Tier.Smart), policy.GoOn(Tier.Deep)));
        Assert.Equal(Tier.Deep, policy.Start(most, ScreenState.None));
        ledger.NotePlan([], paysExtra: true);
        Assert.Equal(Tier.Quick, policy.GoOn(Tier.Deep));
        Assert.Equal(Tier.Quick, policy.Start(most, ScreenState.None));
        Assert.Null(policy.Escalate(Tier.Quick));
    }

    private static readonly ScreenState Big = new() { App = "Chrome", Controls = [.. Enumerable.Range(1, 150).Select(n => new Control(n, "button", "b" + n, default))] };

    [Theory]
    [InlineData("volume to forty")]
    [InlineData("archive this")]
    [InlineData("Archive the email from Dana.")]
    [InlineData("reply to Dana saying Friday works, don't send it yet")]
    [InlineData("what's 18 percent of 240")]
    [InlineData("What's the weather tomorrow?")]
    [InlineData("open notepad, type hello and save it")]
    [InlineData("search youtube for lo-fi and play the first one")]
    [InlineData("open my research folder")]
    [InlineData("remind me to compare the two offers tomorrow at nine")]
    [InlineData("type I think we should compare the proposals and organize a meeting before we write the final report for everyone")]
    [InlineData("translate this to Spanish")]
    [InlineData("summarize this page")]
    [InlineData("make this sound friendlier")]
    [InlineData("set the priority to high")]
    [InlineData("why is the sky blue")]
    [InlineData("why is my computer so slow")]
    [InlineData("write an email to anna at example dot com that the report will be late, but don't send it yet")]
    [InlineData("move this to the archive every day")]
    [InlineData("add milk to my shopping list")]
    [InlineData("add milk from the list")]
    [InlineData("copy the link from the table")]
    [InlineData("put the volume up all the way")]
    [InlineData("copy all of this")]
    [InlineData("put all my windows on the left")]
    [InlineData("put this in all caps")]
    [InlineData("log me out of all accounts")]
    [InlineData("put on some music for everyone")]
    [InlineData("add all the best at the end of this mail")]
    [InlineData("log my hours in the tracker every day")]
    [InlineData("put this on the list")]
    [InlineData("add this song to my playlist")]
    [InlineData("put chrome on the left and word on the right")]
    [InlineData("type hello everyone")]
    [InlineData("put the total under the costs")]
    [InlineData("save this scene")]
    [InlineData("open my thesis scene")]
    [InlineData("snap this to the left")]
    [InlineData("cancel that")]
    [InlineData("cancel the pasta timer")]
    [InlineData("type please delete my account")]
    [InlineData("remind me to delete the old photos tonight")]
    [InlineData("undo that")]
    [InlineData("")]
    public void Everyday_requests_start_quick_even_on_a_big_screen(string request) => Assert.Equal(Tier.Quick, TierPolicy.Judge(request, Big));

    [Theory]
    [InlineData("Compare these two laptops")]
    [InlineData("which one should I buy")]
    [InlineData("what should I say to him")]
    [InlineData("why won’t my printer work")]
    [InlineData("the wifi isn't working")]
    [InlineData("write a cover letter for this job")]
    [InlineData("write a 500 word essay on tides")]
    [InlineData("organize my downloads folder")]
    [InlineData("archive all the newsletters")]
    [InlineData("delete every email from the gym")]
    [InlineData("put everyone on this list into the new hire form")]
    [InlineData("add only the engineers from this list to the new hire form")]
    [InlineData("put the first five people on this list into the new hire form")]
    [InlineData("take the list from the spreadsheet and enter every name in the form")]
    [InlineData("copy each row into the CRM")]
    [InlineData("create a contact for each row in the sheet")]
    [InlineData("go through the spreadsheet and make an invoice for every client")]
    [InlineData("sign everyone up from this sheet")]
    [InlineData("make a calendar event for each date here")]
    [InlineData("enter all of these into the form")]
    [InlineData("why is my printer not printing")]
    [InlineData("set up my desk for writing the thesis")]
    [InlineData("build me a workspace for laptop shopping")]
    [InlineData("open the invoice, copy the total, find the budget sheet, paste it there and email it to Sam")]
    [InlineData("write an email to my landlord that says the heating has been out since Monday and that I want a date for the repair in writing")]
    [InlineData("where do I change the margins")]
    [InlineData("show me how to add a layer mask")]
    [InlineData("which button do I press to buy this")]
    [InlineData("delete this one please")]
    [InlineData("delete this")]
    [InlineData("Get rid of this.")]
    [InlineData("delete order 118")]
    [InlineData("throw the old draft of my thesis away")]
    [InlineData("remove Sam from the group")]
    [InlineData("cancel my dentist appointment")]
    [InlineData("empty the recycle bin")]
    public void Requests_that_need_thought_start_smart(string request) => Assert.Equal(Tier.Smart, TierPolicy.Judge(request, ScreenState.None));

    /// <summary>What only sounds like deleting, judging or many things: the name of a tab, one button, how words look, a question.</summary>
    [Theory]
    [InlineData("open the trash")]
    [InlineData("what's in my trash")]
    [InlineData("how do I cancel my subscription")]
    [InlineData("open the remove background tool")]
    [InlineData("open the organize tab")]
    [InlineData("open the plan a trip page")]
    [InlineData("review my calendar")]
    [InlineData("get the desktop for me")]
    [InlineData("reply to all")]
    [InlineData("mark all as read")]
    [InlineData("move all my windows to the left")]
    [InlineData("make the statement bigger")]
    [InlineData("remove the bold")]
    [InlineData("clear all my notifications")]
    [InlineData("log in to all my accounts")]
    [InlineData("why is my laptop slow")]
    [InlineData("what's the best restaurant near me")]
    [InlineData("what should I wear today")]
    [InlineData("open the trash please")]
    [InlineData("show me the trash")]
    [InlineData("is the letter from the bank in the trash?")]
    [InlineData("please open the trash")]
    [InlineData("click on compare prices")]
    [InlineData("restore the photo from the trash")]
    [InlineData("how do I delete a page in word")]
    [InlineData("click the organize tab")]
    [InlineData("press compare")]
    [InlineData("go to the plan my trip page")]
    [InlineData("open the delete account page")]
    [InlineData("mark everything as read")]
    [InlineData("reply to all saying Friday works")]
    [InlineData("reply to all with a thumbs up")]
    [InlineData("make the presentation full screen")]
    [InlineData("make the report a bit bigger")]
    [InlineData("clear the search box")]
    [InlineData("clear the clipboard")]
    [InlineData("drop a pin here")]
    [InlineData("take a photo of my list")]
    [InlineData("send Dana a message that I owe her 50 dollars")]
    [InlineData("send the invoice to Dana")]
    [InlineData("pay attention to the time")]
    [InlineData("remind me to pay the rent")]
    [InlineData("review my schedule")]
    [InlineData("get my desktop back")]
    [InlineData("close all the tabs")]
    [InlineData("close all windows")]
    [InlineData("remove the formatting from this paragraph")]
    [InlineData("make it clear to the list that we start at nine")]
    [InlineData("read the drop down list")]
    [InlineData("add this to my cart")]
    [InlineData("write an email to Dana about the long meeting")]
    public void What_only_sounds_involved_starts_quick(string request) => Assert.Equal(Tier.Quick, TierPolicy.Judge(request, Big));

    /// <summary>Things go, money goes, a form is filled, or the answer has to be found in several places. Half a second more is less than a wrong row.</summary>
    [Theory]
    [InlineData("the wifi is not working")]
    [InlineData("make a report")]
    [InlineData("give me a report")]
    [InlineData("delete the last word")]
    [InlineData("erase the last line")]
    [InlineData("remove the filter")]
    [InlineData("discard changes")]
    [InlineData("clear my calendar for friday")]
    [InlineData("clear the table")]
    [InlineData("take the meeting with Dana off my calendar")]
    [InlineData("drop row three")]
    [InlineData("unsubscribe from this newsletter")]
    [InlineData("close all the tabs except this one")]
    [InlineData("transfer 50 dollars to Dana")]
    [InlineData("fill out the form with my details")]
    [InlineData("fill in this form")]
    [InlineData("add all of these to my cart")]
    [InlineData("write a long email to my landlord about the heating")]
    [InlineData("debug this")]
    [InlineData("solve this equation")]
    [InlineData("do my homework")]
    [InlineData("which emails need an answer")]
    [InlineData("find all emails from Dana about the budget and tell me what we decided")]
    [InlineData("what should I do today")]
    [InlineData("review the pull request")]
    [InlineData("review this")]
    [InlineData("open the trash and delete everything in it")]
    [InlineData("open the first two tabs to compare them")]
    [InlineData("go to my calendar and cancel the meeting with Dana")]
    [InlineData("click the delete button")]
    [InlineData("move this to the trash")]
    [InlineData("put the old draft in the recycle bin")]
    [InlineData("trash this email")]
    [InlineData("empty trash")]
    [InlineData("remove the bold and delete the title")]
    [InlineData("remove the bold text")]
    [InlineData("reply to all of these")]
    [InlineData("reply to all unread emails")]
    [InlineData("mark all the emails from Dana as read")]
    [InlineData("move all the emails from Dana to the archive")]
    [InlineData("move all my windows to the left except chrome")]
    [InlineData("clear my schedule")]
    [InlineData("clear the second column")]
    [InlineData("I want you to clear my calendar")]
    [InlineData("drop the last column")]
    [InlineData("take Sam off the roster")]
    [InlineData("transfer $50 to Dana")]
    [InlineData("send Dana fifty dollars")]
    [InlineData("pay the electricity bill")]
    [InlineData("pay Dana 20 euros")]
    [InlineData("close everything except Word")]
    [InlineData("compare these")]
    [InlineData("debug it")]
    [InlineData("review the contract")]
    [InlineData("does this mail need a reply")]
    [InlineData("what did we agree on with Dana")]
    [InlineData("write a longer reply")]
    [InlineData("fill out this application")]
    [InlineData("put all of these in my basket")]
    [InlineData("make a presentation about tides")]
    [InlineData("open my inbox delete the newest email")]
    [InlineData("open the trash empty it and delete the folder")]
    [InlineData("clear out the trash")]
    [InlineData("take this file to the recycle bin")]
    [InlineData("what is this and put it in the trash")]
    [InlineData("how do I delete this")]
    [InlineData("go to the gym folder and organize my photos")]
    public void What_deletes_pays_or_weighs_starts_smart(string request) => Assert.Equal(Tier.Smart, TierPolicy.Judge(request, ScreenState.None));

    /// <summary>One yes covers all that a list job saves, so the words that only choose the model must not make one.</summary>
    [Theory]
    [InlineData("add all of these to my cart")]
    [InlineData("fill in this form")]
    [InlineData("fill out the form with my details")]
    [InlineData("transfer 50 dollars to Dana")]
    [InlineData("reply to all of these")]
    public void Starting_smart_is_no_list_job(string request) => Assert.False(TierPolicy.ListJob(TierPolicy.Folded(request)), request);

    [Theory]
    [InlineData("next")]
    [InlineData("done")]
    [InlineData("I did it")]
    public void What_goes_on_with_a_walk_starts_as_the_walk_did(string request) => Assert.Equal((Tier.Smart, Tier.Quick), (TierPolicy.Judge(request, ScreenState.None, way: true), TierPolicy.Judge(request, ScreenState.None)));

    /// <summary>A miss costs wrong data saved in silence (the quick model on a form of boxes), a false hit a few cents.</summary>
    [Theory]
    [InlineData("put everyone on this list into the new hire form")]
    [InlineData("can you put everyone on this list into the form")]
    [InlineData("enter these people into the form")]
    [InlineData("put them all into the form")]
    [InlineData("fill out the form for these five people")]
    [InlineData("enter the 30 rows into the form")]
    [InlineData("register the people on this list")]
    [InlineData("do the hiring form for everyone here")]
    [InlineData("transfer the names from excel into the website")]
    [InlineData("add the vendors from my notes to vendor desk")]
    [InlineData("enter all of them")]
    [InlineData("enter those people")]
    [InlineData("take the people on this list and put them into the form")]
    [InlineData("put what is on this sheet into the form")]
    [InlineData("put everything on this list into the crm")]
    [InlineData("add all 12 employees to the roster")]
    [InlineData("put the first five people on this list into the new hire form")]
    [InlineData("sign everyone up from this sheet")]
    [InlineData("make a calendar event for each date here")]
    [InlineData("create a contact for each row in the sheet")]
    [InlineData("enter this list into the form")]
    [InlineData("copy the list into the form")]
    [InlineData("copy the table into the form")]
    [InlineData("fill the form with the list")]
    [InlineData("go through the list and enter them")]
    [InlineData("enter my contacts into the crm")]
    [InlineData("put these into the form")]
    [InlineData("fill in one form per person")]
    public void A_list_that_goes_somewhere_is_a_list_job(string request) => Assert.True(TierPolicy.ListJob(TierPolicy.Folded(request)), request);

    [Theory]
    [InlineData("make the page full screen on every monitor")]
    [InlineData("copy all the text on this page")]
    [InlineData("add the song in this list to my favorites")]
    [InlineData("put milk on the shopping list and send it to mia")]
    [InlineData("sign in to every site")]
    [InlineData("create a table with all the months")]
    [InlineData("add milk to my shopping list")]
    [InlineData("add milk from the list")]
    [InlineData("copy the link from the table")]
    [InlineData("copy all the files from downloads to documents")]
    [InlineData("put all my windows on the left")]
    [InlineData("put the names in alphabetical order")]
    [InlineData("press enter on every form")]
    [InlineData("type hello and press enter for everyone")]
    [InlineData("log my hours in the tracker every day")]
    [InlineData("make a backup for every day")]
    [InlineData("read me the names on this list")]
    [InlineData("put on some music for everyone")]
    [InlineData("enter full screen on every monitor")]
    [InlineData("add everything to the shopping list")]
    [InlineData("put my contacts on the left")]
    [InlineData("put this on the list")]
    [InlineData("copy the table into the email")]
    [InlineData("book one room per night")]
    public void Everyday_orders_are_no_list_job(string request) => Assert.False(TierPolicy.ListJob(TierPolicy.Folded(request)), request);

    [Theory]
    [InlineData("deal with this for me")]
    [InlineData("fill this in for me")]
    [InlineData("archive everything except the ones from people")]
    public void Vague_words_need_thought_only_on_a_big_screen(string request)
    {
        Assert.Equal(Tier.Quick, TierPolicy.Judge(request, ScreenState.None));
        Assert.Equal(Tier.Smart, TierPolicy.Judge(request, Big));
    }
}

public class ClaudeLocatorTests
{
    private const string Home = @"C:\Users\me", Roaming = @"C:\Users\me\AppData\Roaming", Local = @"C:\Users\me\AppData\Local";

    private static string? Find(string path, string[] files, Func<string, IEnumerable<string>>? folders = null) =>
        ClaudeLocator.Find(new(Home, Roaming, Local, [path], n => n == "APPDATA" ? Roaming : null), f => files.Contains(f, StringComparer.OrdinalIgnoreCase), folders ?? (_ => []));

    [Fact]
    public void The_native_program_is_found_where_each_installer_puts_it()
    {
        Assert.Equal(Home + @"\.local\bin\claude.exe", Find(@"C:\x", [Home + @"\.local\bin\claude.exe", @"C:\x\claude.exe"]));
        Assert.Equal(Local + @"\Microsoft\WinGet\Links\claude.exe", Find("", [Local + @"\Microsoft\WinGet\Links\claude.exe"]));
        Assert.Equal(@"D:\my tools\claude.exe", Find(@"C:\Windows;""D:\my tools\"";;", [@"D:\my tools\claude.exe"]));
        Assert.Equal(Roaming + @"\bin\claude.exe", Find(@"%NOPE%\a;%APPDATA%\bin", [Roaming + @"\bin\claude.exe"]));
        Assert.Null(Find(@"C:\Windows", []));
    }

    [Fact]
    public void An_npm_install_gives_its_native_program_and_never_the_script()
    {
        var npm = Roaming + @"\npm";
        const string inside = @"\node_modules\@anthropic-ai\claude-code\bin\claude.exe";
        Assert.Null(Find(npm, [npm + @"\claude.cmd"]));
        Assert.Equal(npm + inside, Find("", [npm + @"\claude.cmd", npm + inside]));
        const string nested = @"\node_modules\@anthropic-ai\claude-code\node_modules\@anthropic-ai\claude-code-win32-x64\claude.exe";
        Assert.Equal(@"C:\nodejs" + nested, Find(@"C:\nodejs\", [@"C:\nodejs\claude.cmd", @"C:\nodejs" + nested]));
    }

    [Fact]
    public void The_desktop_apps_copy_is_the_last_resort_newest_first()
    {
        var root = Roaming + @"\Claude\claude-code";
        IEnumerable<string> Folders(string d) => d == root ? [root + @"\2.1.9", root + @"\2.1.30", root + @"\temp"] : [];
        Assert.Equal(root + @"\2.1.30\claude.exe", Find("", [root + @"\2.1.9\claude.exe", root + @"\2.1.30\claude.exe"], Folders));
        Assert.Equal(@"C:\a\claude.exe", Find(@"C:\a", [@"C:\a\claude.exe", root + @"\2.1.30\claude.exe"], Folders));
    }

    [Fact]
    public void The_sign_in_answer_is_read_and_doubt_is_not_a_no()
    {
        var plan = ClaudeLocator.ReadStatus("c", "note\n{ \"loggedIn\": true, \"authMethod\": \"claude.ai\", \"subscriptionType\": \"max\" }\n");
        Assert.Equal(new ClaudeStatus("c", true, "max"), plan);
        Assert.True(plan.Usable);
        Assert.False(ClaudeLocator.ReadStatus("c", "{\"loggedIn\": false, \"authMethod\": \"none\"}").Usable);
        Assert.True(ClaudeLocator.ReadStatus("c", "{\"loggedIn\": true, \"authMethod\": \"api_key\"}").PaysPerUse);
        Assert.Equal(new ClaudeStatus("c", null), ClaudeLocator.ReadStatus("c", "unknown command"));
        Assert.True(new ClaudeStatus("c", null).Usable);
    }

    [Fact]
    public void Git_bash_is_found_for_Claude_Code() =>
        Assert.Equal(@"C:\Program Files\Git\bin\bash.exe", ClaudeEnvironment.GitBash(p => p == @"C:\Program Files\Git\bin\bash.exe", n => n == "ProgramFiles" ? @"C:\Program Files" : null));
}
