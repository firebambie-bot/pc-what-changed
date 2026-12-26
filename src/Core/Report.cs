namespace PcWhatChanged.Core;

/// <summary>A sentence with values to insert. Dates are kept as dates until a language is chosen.</summary>
public sealed record Note(string Key, params IReadOnlyList<object> Args);

/// <summary>A trace of trouble found in Windows' logs. It helps to date a problem, it is not a change.</summary>
public sealed record Sign(string Kind, string Detail, DateTimeOffset First, DateTimeOffset Last, int Count);

/// <summary>Everything one report says, whatever the way it is shown.</summary>
public sealed record Report
{
    /// <summary>True when the report is rebuilt from Windows' own history, without an earlier snapshot.</summary>
    public required bool FromHistory { get; init; }
    public required DateTimeOffset From { get; init; }
    public required DateTimeOffset To { get; init; }
    public ProblemStart? Problem { get; init; }
    public bool DifferentMachines { get; init; }
    public required IReadOnlyList<MachineInfo> Machines { get; init; }
    public required string ToolVersion { get; init; }
    /// <summary>Most useful first.</summary>
    public required IReadOnlyList<RankedChange> Changes { get; init; }
    public IReadOnlyList<HiddenChange> Hidden { get; init; } = [];
    public IReadOnlyList<NotComparable> NotComparable { get; init; } = [];
    /// <summary>What this report cannot show.</summary>
    public IReadOnlyList<Note> Missing { get; init; } = [];
    public IReadOnlyList<Sign> Signs { get; init; } = [];

    public static Report Compare(Snapshot before, Snapshot after, IReadOnlyList<Snapshot> between, ProblemStart? problem, params IReadOnlyList<Note> missing)
    {
        if (before.TakenAt > after.TakenAt) (before, after) = (after, before);
        var result = Comparer.Compare(before, after);
        var dates = Dating.Find(before, after, between, result.Changes);
        return new Report
        {
            FromHistory = false,
            From = result.From,
            To = result.To,
            Problem = problem,
            DifferentMachines = result.DifferentMachines,
            Machines = [before.Machine, after.Machine],
            ToolVersion = after.ToolVersion,
            Changes = Sort(result.Changes.Zip(dates, (c, when) => Ranking.Rank(c, when, problem))),
            Hidden = result.Hidden,
            NotComparable = result.NotComparable,
            Missing = missing,
        };
    }

    public static IReadOnlyList<RankedChange> Sort(IEnumerable<RankedChange> changes, bool latestFirst = false)
    {
        var order = Sources.All.ToList();
        return changes.OrderBy(r => r.Level)
            .ThenBy(r => r.Raised ? 1 : 0)
            .ThenBy(r => r.Timing == Timing.JustBefore ? 0 : 1)
            .ThenByDescending(r => latestFirst ? r.When.To : default)
            .ThenBy(r => order.IndexOf(r.Change.Source))
            .ThenBy(r => r.Change.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
