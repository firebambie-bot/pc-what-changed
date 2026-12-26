using System.Globalization;
using PcWhatChanged.Collect;
using PcWhatChanged.Core;

namespace PcWhatChanged.App;

/// <summary>A problem to show to the user as it is, already in their language.</summary>
internal sealed class UserException(string message) : Exception(message);

/// <summary>What the command line and the window have in common.</summary>
internal sealed class Workflow(SnapshotStore store, int keep, Texts t)
{
    public SnapshotStore Store { get; } = store;
    public int Keep { get; } = keep;

    public (Snapshot Snapshot, int Deleted) TakeSnapshot(TimeSpan? sourceTimeout = null)
    {
        var snapshot = SnapshotTaker.Take(Store.NewId, sourceTimeout);
        return (snapshot, Store.Save(snapshot, Keep));
    }

    private static DateTimeOffset StartOfPeriod(Snapshot now, ProblemStart? problem) =>
        problem is { } p ? p.From - ProblemStart.Margin : now.TakenAt - Core.History.DefaultPeriod;

    public static Report History(Snapshot now, ProblemStart? problem)
    {
        var from = StartOfPeriod(now, problem);
        var (events, logs) = HistoryReader.Read(from);
        return Core.History.Build(now, from, problem, events, logs);
    }

    /// <summary>
    /// The fullest answer possible: compares snapshots as far back as they go,
    /// and completes with Windows' own history for the time before.
    /// </summary>
    public Report Diagnose(Snapshot now, ProblemStart? problem)
    {
        var history = History(now, problem);
        var earlier = Store.ListIds().Where(id => SnapshotStore.TimeOf(id) < now.TakenAt.AddSeconds(-1) && id != now.Id).ToList();
        if (earlier.Count == 0) return history;

        // Best first: the newest one before the period, then the oldest ones. A damaged file must not stop the search.
        var from = StartOfPeriod(now, problem);
        foreach (var id in earlier.Where(id => SnapshotStore.TimeOf(id) <= from).Concat(earlier.Where(id => SnapshotStore.TimeOf(id) > from).Reverse()))
        {
            Snapshot first;
            try { first = Store.Load(id); }
            catch (SnapshotFormatException) { continue; }
            var comparison = Compare(first, now, problem);
            return first.TakenAt <= from ? comparison with { Signs = history.Signs } : Report.Combine(history, comparison);
        }
        return history;
    }

    public Report CompareLatest(ProblemStart? problem)
    {
        var ids = Store.ListIds();
        if (ids.Count < 2) throw new UserException(t.Format("compare.needTwo", ids.Count));
        if (problem is not { } start) return Compare(Load(ids[1]), Load(ids[0]), null);

        var (first, quality) = Store.FindBaseline(start);
        if (first == ids[0]) throw new UserException(t["compare.same"]);
        Note[] missing = quality == Baseline.Good ? []
            : [new Note(quality == Baseline.TooRecent ? "missing.tooRecent" : "missing.shortMargin", SnapshotStore.TimeOf(first!))];
        return Compare(Load(first!), Load(ids[0]), problem, missing);
    }

    public Report Compare(string first, string second, ProblemStart? problem) => Compare(Load(Find(first)), Load(Find(second)), problem);

    private Report Compare(Snapshot first, Snapshot second, ProblemStart? problem, params IReadOnlyList<Note> missing)
    {
        var (low, high) = first.TakenAt < second.TakenAt ? (first.Id, second.Id) : (second.Id, first.Id);
        var between = new List<Snapshot>();
        foreach (var id in Store.ListIds().Where(id => string.CompareOrdinal(id, low) > 0 && string.CompareOrdinal(id, high) < 0))
        {
            // They only make dates more precise: a damaged one is not worth stopping for.
            try { between.Add(Store.Load(id)); }
            catch (SnapshotFormatException) { }
        }
        return Report.Compare(first, second, between, problem, missing);
    }

    private string Find(string text)
    {
        var ids = Store.ListIds();
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= ids.Count) return ids[n - 1];
        return ids.FirstOrDefault(id => id.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? throw new UserException(t.Format("error.unknownSnapshot", text));
    }

    private Snapshot Load(string id)
    {
        try { return Store.Load(id); }
        catch (SnapshotFormatException e)
        {
            throw new UserException(e.Newer ? t.Format("error.newer", id) : t.Format("error.unreadable", id, e.Message));
        }
    }
}
