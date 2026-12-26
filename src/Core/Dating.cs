using System.Globalization;

namespace PcWhatChanged.Core;

/// <summary>When a change happened: somewhere between two moments, or at one precise moment.</summary>
public readonly record struct When(DateTimeOffset From, DateTimeOffset To)
{
    public static When At(DateTimeOffset moment) => new(moment, moment);

    /// <summary>A day known without its time, as in the installation date of a program.</summary>
    public static When Day(DateTime day) => new(new DateTimeOffset(day.Date), new DateTimeOffset(day.Date.AddDays(1)));
}

/// <summary>When the problem started, as told by the user: a whole day, or a precise time.</summary>
public readonly record struct ProblemStart(DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>The cause may come some days before the effect, for example when a restart was needed.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromDays(3);

    /// <summary>
    /// A change counts as "just before" when it dates from the day before, or from the snapshot around it.
    /// A wider rule would move almost every change up and the ranking would say nothing any more.
    /// </summary>
    private static readonly TimeSpan DayBefore = TimeSpan.FromDays(1), BetweenTwoSnapshots = TimeSpan.FromDays(1);

    /// <summary>The change cannot explain the problem.</summary>
    public bool IsBefore(When change) => change.From >= To;

    public bool IsJustAfter(When change) =>
        !IsBefore(change) && change.From >= From - DayBefore - BetweenTwoSnapshots && change.To <= To + BetweenTwoSnapshots;

    public static bool TryParse(string text, out ProblemStart start)
    {
        start = default;
        if (DateTimeOffset.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var day))
            start = new(day, new DateTimeOffset(day.LocalDateTime.Date.AddDays(1)));
        else if (DateTimeOffset.TryParseExact(text, ["yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var moment))
            start = new(moment, moment);
        else return false;
        return true;
    }
}

public static class Dating
{
    /// <summary>
    /// Narrows down when each change happened, thanks to the snapshots taken in between
    /// and to the dates that Windows itself stores.
    /// </summary>
    public static IReadOnlyList<When> Find(Snapshot before, Snapshot after, IReadOnlyList<Snapshot> between, IReadOnlyList<Change> changes)
    {
        if (before.TakenAt > after.TakenAt) (before, after) = (after, before);
        // Newest first: walk back until the change is not there yet.
        var steps = between.Where(s => s.TakenAt > before.TakenAt && s.TakenAt < after.TakenAt)
            .OrderByDescending(s => s.TakenAt)
            .Select(s => (s.TakenAt, Result: Comparer.Compare(s, after)))
            .Select(s => (s.TakenAt,
                Unknown: s.Result.NotComparable.Select(n => n.Source).ToHashSet(),
                Pending: s.Result.Changes.Concat(s.Result.Hidden.Select(h => h.Change)).Select(Id).ToHashSet(StringComparer.OrdinalIgnoreCase)))
            .ToList();

        return changes.Select(change =>
        {
            var window = new When(before.TakenAt, after.TakenAt);
            if (change.Source != Sources.Disks)
            {
                foreach (var step in steps.Where(s => !s.Unknown.Contains(change.Source)))
                {
                    if (step.Pending.Contains(Id(change)))
                    {
                        window = window with { From = step.TakenAt };
                        break;
                    }
                    window = window with { To = step.TakenAt };
                }
            }
            return OwnDate(change) is { } own && own.To >= window.From && own.From <= window.To ? own : window;
        }).ToList();
    }

    private static string Id(Change c) => c.Source + "|" + (c.After ?? c.Before!).Key;

    public static When? OwnDate(Change change)
    {
        if (change.After is not { } item) return null;
        if (change.Source == Sources.Programs && DateTime.TryParseExact(item.Get("installDate"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return When.Day(day);
        if (change.Source == Sources.Updates && DateTimeOffset.TryParse(item.Get("date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment))
            return When.At(moment);
        return null;
    }
}
