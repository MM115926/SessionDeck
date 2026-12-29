using System.Text;
using System.Text.Json;
using SessionDeck.Core;

namespace SessionDeck.Tests;

public sealed class PlanUsageTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    private readonly string _dir = Directory.CreateTempSubdirectory("sessiondeck-").FullName;
    private readonly ClaudePaths _paths;
    private int _writes;

    public PlanUsageTests() => _paths = new ClaudePaths(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private void Write(string file, string text)
    {
        File.WriteAllText(file, text, new UTF8Encoding(true));
        File.SetLastWriteTimeUtc(file, Now.UtcDateTime.AddSeconds(++_writes));
    }

    private void StatusLine(double fiveHour, DateTimeOffset resets) => Write(_paths.StatusLineLimits, JsonSerializer.Serialize(new
    {
        updated = Now.ToUnixTimeMilliseconds(),
        rate_limits = new
        {
            five_hour = new { used_percentage = fiveHour, resets_at = resets.ToUnixTimeSeconds() },
            seven_day = new { used_percentage = 4, resets_at = Now.AddDays(6).ToUnixTimeSeconds() },
        },
    }));

    private void Configuration(double fiveHour, DateTimeOffset resets) => Write(_paths.Configuration, JsonSerializer.Serialize(new
    {
        cachedUsageUtilization = new
        {
            fetchedAtMs = Now.AddHours(-1).ToUnixTimeMilliseconds(),
            utilization = new { five_hour = new { utilization = fiveHour, resets_at = resets }, seven_day = (object?)null },
        },
    }));

    [Fact]
    public void Nothing_is_reported_without_files() => Assert.Null(new PlanUsageReader(_paths).Read(Now));

    [Fact]
    public void Configuration_file_is_enough()
    {
        Configuration(7, Now.AddHours(4));
        var usage = new PlanUsageReader(_paths).Read(Now)!;
        Assert.Equal(new UsageLimit(7, Now.AddHours(4)), usage.FiveHour);
        Assert.Null(usage.SevenDay);
        Assert.Equal(Now.AddHours(-1), usage.Updated);
    }

    [Fact]
    public void The_higher_figure_of_the_same_window_wins()
    {
        Configuration(7, Now.AddHours(4));
        StatusLine(30.5, Now.AddHours(4).AddSeconds(1));
        var reader = new PlanUsageReader(_paths);
        Assert.Equal((30.5, 4d, Now), (reader.Read(Now)!.FiveHour!.Percent, reader.Read(Now)!.SevenDay!.Percent, reader.Read(Now)!.Updated));

        // Another session, idle for a while, repeats its old figure.
        StatusLine(25, Now.AddHours(4));
        Assert.Equal(30.5, reader.Read(Now)!.FiveHour!.Percent);
    }

    [Fact]
    public void A_new_window_replaces_the_old_one_and_an_expired_one_is_dropped()
    {
        StatusLine(90, Now.AddHours(1));
        var reader = new PlanUsageReader(_paths);
        Assert.Equal(90, reader.Read(Now)!.FiveHour!.Percent);
        Assert.Null(reader.Read(Now.AddHours(2))!.FiveHour);

        StatusLine(2, Now.AddHours(6));
        Assert.Equal(2, reader.Read(Now.AddHours(2))!.FiveHour!.Percent);
    }

    [Theory]
    [InlineData("{\"rate_limits\":")]
    [InlineData("[]")]
    [InlineData("{\"updated\":\"x\",\"rate_limits\":{\"five_hour\":7}}")]
    [InlineData("{\"rate_limits\":{\"five_hour\":{\"used_percentage\":\"7\",\"resets_at\":true}}}")]
    public void Broken_or_unknown_formats_keep_the_last_figures(string text)
    {
        StatusLine(30, Now.AddHours(4));
        var reader = new PlanUsageReader(_paths);
        reader.Read(Now);
        Write(_paths.StatusLineLimits, text);
        Assert.Equal(30, reader.Read(Now)!.FiveHour!.Percent);
    }
}
