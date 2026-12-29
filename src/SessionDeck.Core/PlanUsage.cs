using System.Text.Json;

namespace SessionDeck.Core;

public sealed record UsageLimit(double Percent, DateTimeOffset Resets);

/// <summary>How much of the plan limits is spent. A window that has already restarted, or was never reported, is null.</summary>
public sealed record PlanUsage(UsageLimit? FiveHour, UsageLimit? SevenDay, DateTimeOffset Updated);

/// <summary>
/// Reads the plan limits from the two places where they reach the disk: a file kept by the status line, which is live,
/// and the copy in the configuration file, which is always there but can be more than half an hour old.
/// </summary>
public sealed class PlanUsageReader(ClaudePaths paths)
{
    private static readonly TimeSpan SameWindow = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, DateTime> _stamps = [];
    private PlanUsage? _known;

    public PlanUsage? Read(DateTimeOffset now)
    {
        Load(paths.StatusLineLimits, root => Parse(root, "updated", "rate_limits", "used_percentage"));
        Load(paths.Configuration, root => root.TryGetProperty("cachedUsageUtilization", out var cached)
            ? Parse(cached, "fetchedAtMs", "utilization", "utilization") : null);
        return _known is null ? null : _known with { FiveHour = Current(_known.FiveHour), SevenDay = Current(_known.SevenDay) };

        UsageLimit? Current(UsageLimit? limit) => limit?.Resets > now ? limit : null;
    }

    private void Load(string file, Func<JsonElement, PlanUsage?> parse)
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(file);
            if (!File.Exists(file) || _stamps.GetValueOrDefault(file) == stamp) return;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            if (parse(doc.RootElement) is { } read) _known = _known is null ? read : Merge(_known, read);
            _stamps[file] = stamp;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FormatException)
        {
            // File half written or in another format: the next pass tries again.
        }
    }

    private static PlanUsage Merge(PlanUsage a, PlanUsage b) => new(
        Latest(a.FiveHour, b.FiveHour), Latest(a.SevenDay, b.SevenDay), a.Updated > b.Updated ? a.Updated : b.Updated);

    /// <summary>
    /// An idle session keeps reporting the figures of its last reply, so the time of a report says little.
    /// Usage only grows within a window: of two reports of the same one, the higher is the newer.
    /// </summary>
    private static UsageLimit? Latest(UsageLimit? a, UsageLimit? b)
    {
        if (a is null || b is null) return a ?? b;
        if ((a.Resets - b.Resets).Duration() > SameWindow) return a.Resets > b.Resets ? a : b;
        return a.Percent >= b.Percent ? a : b;
    }

    private static PlanUsage? Parse(JsonElement root, string updated, string limits, string percent)
    {
        if (!root.TryGetProperty(limits, out var all) || all.ValueKind != JsonValueKind.Object) return null;
        var at = root.TryGetProperty(updated, out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms.GetInt64()) : default;
        return new PlanUsage(Limit(all, "five_hour", percent), Limit(all, "seven_day", percent), at);
    }

    private static UsageLimit? Limit(JsonElement all, string name, string percent)
    {
        if (!all.TryGetProperty(name, out var limit) || limit.ValueKind != JsonValueKind.Object) return null;
        if (!limit.TryGetProperty(percent, out var used) || used.ValueKind != JsonValueKind.Number) return null;
        if (!limit.TryGetProperty("resets_at", out var resets)) return null;
        return resets.ValueKind switch
        {
            JsonValueKind.Number => new(used.GetDouble(), DateTimeOffset.FromUnixTimeSeconds((long)resets.GetDouble())),
            JsonValueKind.String => new(used.GetDouble(), resets.GetDateTimeOffset()),
            _ => null,
        };
    }
}
