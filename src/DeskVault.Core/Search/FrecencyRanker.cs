namespace DeskVault.Core.Search;

public sealed record UsageRecord(string Key, int Count, DateTime LastUsed);

/// <summary>Frequency × recency weighting (Firefox-style buckets).</summary>
public static class FrecencyRanker
{
    public static double RecencyWeight(DateTime lastUsed, DateTime now)
    {
        var age = now - lastUsed;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        if (age <= TimeSpan.FromHours(4)) return 100;
        if (age <= TimeSpan.FromDays(1)) return 80;
        if (age <= TimeSpan.FromDays(3)) return 60;
        if (age <= TimeSpan.FromDays(7)) return 40;
        if (age <= TimeSpan.FromDays(30)) return 20;
        if (age <= TimeSpan.FromDays(90)) return 10;
        return 5;
    }

    public static double Score(UsageRecord? usage, DateTime now) =>
        usage == null || usage.Count <= 0 ? 0 : usage.Count * RecencyWeight(usage.LastUsed, now);

    /// <summary>Bonus added to a match score; logarithmic so text relevance still dominates.</summary>
    public static double Boost(UsageRecord? usage, DateTime now)
    {
        var f = Score(usage, now);
        return f <= 0 ? 0 : Math.Min(45, Math.Log(1 + f) * 6);
    }
}
