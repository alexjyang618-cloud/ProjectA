using System.Text;
using Cue.Core.Claude;

namespace Cue.Core.Tests.Claude;

public class TurnReaderTests
{
    private static string Start(string id = "m1") => $$$$$"""{"type":"stream_event","event":{"type":"message_start","message":{"id":"{{{{{id}}}}}"}}}""";
    private static string Text(string s) => $$$$$"""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":{{{{{System.Text.Json.JsonSerializer.Serialize(s)}}}}}}}}""";
    private static string Stop(string why) => $$$$$"""{"type":"stream_event","event":{"type":"message_delta","delta":{"stop_reason":"{{{{{why}}}}}"}}}""";
    private const string Block = """{"type":"stream_event","event":{"type":"content_block_start","content_block":{"type":"text"}}}""";
    private const string Retry = """{"type":"system","subtype":"api_retry","attempt":1,"error_status":null,"error":"unknown"}""";
    private const string Good = """{"type":"result","is_error":false,"usage":{"input_tokens":3,"output_tokens":4},"total_cost_usd":0.5}""";

    [Fact]
    public void A_recorded_answer_gives_its_lines_and_its_bill()
    {
        var (lines, activity, reader) = Streams.Read(Streams.Lines("simple"));
        Assert.Equal(["click 14 \"Archive (Dana Reyes)\"", "done"], lines);
        Assert.Equal([BrainActivity.Thinking, BrainActivity.Writing], activity);
        Assert.True(reader.Over);
        Assert.Null(reader.Failure);
        Assert.Equal(new Spent("claude-haiku-test", 2, 1064, 4933, 133, 0.00106394), reader.Spent);
        Assert.Equal(2 + 1064 + 4933 + 133, reader.Context);
    }

    [Fact]
    public void A_recorded_search_says_that_it_searches_and_bills_the_search()
    {
        var (lines, activity, reader) = Streams.Read(Streams.Lines("search"));
        Assert.Equal(6, lines.Count);
        Assert.StartsWith("say \"Congress", lines[0]);
        Assert.Equal("done", lines[^1]);
        Assert.Equal([BrainActivity.Searching, BrainActivity.Thinking, BrainActivity.Writing], activity);
        Assert.Equal(0.01250568, reader.Spent!.Value.Dollars, 6);
    }

    [Fact]
    public void An_interrupted_answer_keeps_its_half_line_to_itself()
    {
        var (lines, _, reader) = Streams.Read(Streams.Lines("interrupted"));
        Assert.Empty(lines);
        Assert.True(reader.Over);
        Assert.True(reader.Spent!.Value.Dollars > 0);
    }

    [Fact]
    public void Lines_go_out_with_their_newline_and_the_last_one_without()
    {
        List<string> lines = [];
        var reader = new TurnReader(lines.Add, _ => { });
        void Feed(string e) { using var d = System.Text.Json.JsonDocument.Parse(e); reader.Read(d.RootElement); }
        Feed(Start()); Feed(Text("click 1 \"A"));
        Assert.Empty(lines);
        Feed(Text("\"\r\ncard\n\n# Hi")); 
        Assert.Equal(["click 1 \"A\"", "card", ""], lines);
        Feed(Text("\nend card\ndo")); Feed(Text("ne"));
        Assert.Equal(["click 1 \"A\"", "card", "", "# Hi", "end card"], lines);
        Feed(Stop("end_turn"));
        Assert.Equal("done", lines[^1]);
        Assert.True(reader.Answered);
        Assert.False(reader.Over);
    }

    /// <summary>The whole piece was thrown away, and with it the end of its line.</summary>
    [Fact]
    public void Half_an_emoji_costs_only_itself()
    {
        var piece = Text("say \"a X\"\ndone").Replace("X", @"\ud83d", StringComparison.Ordinal);
        var (lines, _, _) = Streams.Read([Start(), piece, Stop("end_turn"), Good]);
        Assert.Equal(["say \"a \ufffd\"", "done"], lines);
    }

    [Fact]
    public void A_second_text_block_starts_a_new_line()
    {
        var (lines, _, _) = Streams.Read([Start(), Block, Text("say \"a\""), Block, Text("done"), Stop("end_turn"), Good]);
        Assert.Equal(["say \"a\"", "done"], lines);
    }

    [Fact]
    public void A_line_cut_by_the_size_limit_is_dropped()
    {
        var (lines, _, reader) = Streams.Read([Start(), Text("click 1\ntype \"half"), Stop("max_tokens"), Good]);
        Assert.Equal(["click 1"], lines);
        Assert.Null(reader.Failure);
    }

    [Fact]
    public void A_broken_stream_that_starts_over_the_same_way_runs_nothing_twice()
    {
        var (lines, activity, reader) = Streams.Read([Start(), Text("click 1\nclick 2\ncli"), Retry, Start("m2"), Text("click 1\ncli"), Retry, Start("m3"), Text("click 1\nclick 2\nclick 3\ndone"), Stop("end_turn"), Good]);
        Assert.Equal(["click 1", "click 2", "click 3", "done"], lines);
        Assert.Null(reader.Failure);
        Assert.Contains(BrainActivity.Retrying, activity);
    }

    [Fact]
    public void A_broken_stream_that_starts_over_another_way_ends_there()
    {
        var (lines, _, reader) = Streams.Read([Start(), Text("click 1\nclick 2\n"), Retry, Start("m2"), Text("click 1\nclick 9\ndone"), Stop("end_turn"), Good]);
        Assert.Equal(["click 1", "click 2"], lines);
        Assert.Equal(Failure.BrokeOff, reader.Failure);
    }

    [Fact]
    public void After_a_broken_stream_the_answer_may_come_in_one_piece()
    {
        const string whole = """{"type":"assistant","message":{"id":"m9","content":[{"type":"text","text":"click 1\nclick 2\ndone"}],"stop_reason":"end_turn"}}""";
        var (lines, _, reader) = Streams.Read([Start(), Text("click 1\ncl"), Retry, whole, Good]);
        Assert.Equal(["click 1", "click 2", "done"], lines);
        Assert.True(reader.Answered);
        // The usual repeat of a streamed answer adds nothing.
        const string repeat = """{"type":"assistant","message":{"id":"m1","content":[{"type":"text","text":"done"}]}}""";
        Assert.Equal(["done"], Streams.Read([Start(), Text("done"), repeat, Stop("end_turn"), Good]).Lines);
    }

    [Theory]
    [InlineData("error-limit", BrainState.LimitReached, "5-hour limit")]
    [InlineData("error-401", BrainState.SignedOut, "claude auth login")]
    [InlineData("error-403", BrainState.Broken, "billing")]
    [InlineData("error-404", BrainState.Broken, "settings")]
    [InlineData("error-over", BrainState.Broken, "overloaded")]
    [InlineData("error-burst", BrainState.Broken, "overloaded")]
    [InlineData("error-offline", BrainState.Offline, "internet")]
    public void Recorded_errors_become_a_state_and_a_sentence(string name, BrainState state, string says)
    {
        var (lines, _, reader) = Streams.Read(Streams.Lines(name));
        Assert.Empty(lines);
        Assert.Equal(state, reader.Failure!.State);
        Assert.Contains(says, reader.Failure.Message);
        Assert.EndsWith(".", reader.Failure.Message);
        Assert.False(reader.Failure.Again);
        Assert.Equal(state == BrainState.LimitReached, reader.Failure.Resets is not null);
    }

    [Fact]
    public void Reset_times_read_like_a_person_says_them()
    {
        var now = new DateTimeOffset(new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Local));
        Assert.StartsWith("at ", Failure.When(now.AddHours(3), now));
        Assert.StartsWith("tomorrow at ", Failure.When(now.AddHours(20), now));
        Assert.StartsWith("on Sunday at ", Failure.When(now.AddDays(4), now));
        var opus = Failure.Limit(now.AddDays(4), "seven_day_opus", now);
        Assert.True(opus.OneModel);
        Assert.Contains("weekly limit for opus", opus.Message);
    }

    [Theory]
    [InlineData("error: unknown option '--effort'", "claude update")]
    [InlineData("Not logged in · Please run /login", "claude auth login")]
    [InlineData("Segmentation fault", "unexpectedly")]
    public void The_error_stream_says_why_a_process_ended(string said, string message) => Assert.Contains(message, Failure.FromExit([said]).Message);
}

public class LineBytesTests
{
    /// <summary>Gives at most n bytes per read.</summary>
    private sealed class Drip(byte[] all, int n) : MemoryStream(all)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, n));
    }

    private static List<string> Pump(byte[] bytes, int n, int most = 1 << 26)
    {
        List<string> lines = [];
        LineBytes.Pump(new Drip(bytes, n), l => lines.Add(Encoding.UTF8.GetString(l.Span)), most);
        return lines;
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(5)] [InlineData(4096)]
    public void Characters_split_between_reads_stay_whole(int n) =>
        Assert.Equal(["Zoë: café 😀", "日本語", "last"], Pump(Encoding.UTF8.GetBytes("Zoë: café 😀\n\n日本語\nlast"), n));

    [Fact]
    public void Huge_lines_survive_and_absurd_ones_are_skipped()
    {
        var huge = new string('é', 3_000_000);
        var lines = Pump(Encoding.UTF8.GetBytes("a\n" + huge + "\nb\n"), 100_000);
        Assert.Equal(["a", huge, "b"], lines);
        Assert.Equal(["a", "b"], Pump(Encoding.UTF8.GetBytes("a\n" + huge + "\nb\n"), 100_000, 1 << 20));
    }
}
