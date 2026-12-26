using System.Globalization;
using System.Text;
using System.Text.Json;
using PcWhatChanged.Collect;
using PcWhatChanged.Core;

namespace PcWhatChanged.Cli;

internal static class Program
{
    private const int Ok = 0, Usage = 1, Failure = 2;

    private sealed class UsageException(string message) : Exception(message);

    private sealed class Options
    {
        public List<string> Words { get; } = [];
        public ProblemStart? Problem { get; set; }
        public string Directory { get; set; } = SnapshotStore.DefaultDirectory;
        public int Keep { get; set; } = SnapshotStore.DefaultKeep;
        public string? Out { get; set; }
        public bool Json { get; set; }
        public bool ShowHidden { get; set; }
        public bool Anonymous { get; set; }
        public bool History { get; set; }
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var languageAt = Array.IndexOf(args, "--lang");
        var t = Texts.For(languageAt >= 0 && languageAt + 1 < args.Length ? args[languageAt + 1] : null);
        try
        {
            return Run(Parse(args, t), t);
        }
        catch (UsageException e)
        {
            Console.Error.WriteLine(e.Message);
            return Usage;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(t.Format("error.save", e.Message));
            return Failure;
        }
    }

    private static Options Parse(string[] args, Texts t)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => ++i < args.Length ? args[i] : throw new UsageException(t.Format("error.usage", args[^1]));
            switch (args[i])
            {
                case "--json": o.Json = true; break;
                case "--show-hidden": o.ShowHidden = true; break;
                case "--anonymous": o.Anonymous = true; break;
                case "--history": o.History = true; break;
                case "--since":
                    o.Problem = ProblemStart.TryParse(Next(), out var start) ? start : throw new UsageException(t.Format("error.date", args[i]));
                    break;
                case "--out": o.Out = Path.GetFullPath(Next()); break;
                case "--data-dir": o.Directory = Path.GetFullPath(Next()); break;
                case "--lang": Next(); break;
                case "--keep":
                    if (!int.TryParse(Next(), CultureInfo.InvariantCulture, out var keep) || keep < 2) throw new UsageException(t.Format("error.usage", $"--keep {args[i]}"));
                    o.Keep = keep;
                    break;
                case "-h" or "--help" or "/?": o.Words.Insert(0, "help"); break;
                case ['-', ..]: throw new UsageException(t.Format("error.usage", args[i]));
                default: o.Words.Add(args[i]); break;
            }
        }
        return o;
    }

    private static int Run(Options o, Texts t)
    {
        var store = new SnapshotStore(o.Directory);
        switch (o.Words)
        {
            case [] or ["help", ..]: Console.WriteLine(t["help"]); return Ok;
            case ["snapshot"]: Take(store, o.Keep, t); return Ok;
            case ["list"]: return List(store, t);
            case ["compare"]: return Print(FromSnapshots(store, null, null, o.Problem, t), o, t);
            case ["compare", var a, var b]: return Print(FromSnapshots(store, a, b, o.Problem, t), o, t);
            case ["history"]: return Print(FromHistory(SnapshotTaker.Take(store.NewId), o.Problem), o, t);
            case ["report"]: return Save(o, t, () =>
            {
                var now = Take(store, o.Keep, t);
                return o.History || store.ListIds().Count < 2 ? FromHistory(now, o.Problem) : FromSnapshots(store, null, null, o.Problem, t);
            });
            case ["report", var a, var b] when !o.History: return Save(o, t, () => FromSnapshots(store, a, b, o.Problem, t));
            default: throw new UsageException(t.Format("error.usage", string.Join(' ', o.Words)));
        }
    }

    private static Snapshot Take(SnapshotStore store, int keep, Texts t)
    {
        Console.WriteLine(t["snapshot.running"]);
        var snapshot = SnapshotTaker.Take(store.NewId);
        var deleted = store.Save(snapshot, keep);
        foreach (var source in snapshot.Sources)
        {
            Console.WriteLine($"  {t["source." + source.Source],-24} {t["status." + JsonNamingPolicy.CamelCase.ConvertName(source.Status.ToString())],-14} {t.Format("snapshot.items", source.Items.Count),-14} {(source.DurationMs / 1000.0).ToString("N1", t.Culture)} s");
            if (source.Error is not null) Console.WriteLine($"      {source.Error}");
            if (source.Gaps.Count > 0)
                Console.WriteLine("      " + t.Format("snapshot.gaps", source.Gaps.Count, string.Join(", ", source.Gaps.Take(3).Select(g => $"{g.KeyPrefix} [{g.Reason}]")) + (source.Gaps.Count > 3 ? "..." : "")));
        }
        if (!snapshot.Machine.Elevated) Console.WriteLine(t["snapshot.notElevated"]);
        Console.WriteLine(t.Format("snapshot.done", snapshot.Id, snapshot.DurationMs / 1000.0));
        if (deleted > 0) Console.WriteLine(t.Format("snapshot.deleted", deleted, keep));
        return snapshot;
    }

    private static int List(SnapshotStore store, Texts t)
    {
        var ids = store.ListIds();
        if (ids.Count == 0) Console.WriteLine(t["list.empty"]);
        foreach (var (id, n) in ids.Select((id, n) => (id, n + 1)))
            Console.WriteLine($"{n,4}  {t.Date(SnapshotStore.TimeOf(id)),-20}  {id}");
        Console.WriteLine(t.Format("list.folder", store.Directory));
        return Ok;
    }

    private static Report FromHistory(Snapshot now, ProblemStart? problem)
    {
        var from = problem is { } p ? p.From - ProblemStart.Margin : now.TakenAt - History.DefaultPeriod;
        var (events, logs) = HistoryReader.Read(from);
        return History.Build(now, from, problem, events, logs);
    }

    private static Report FromSnapshots(SnapshotStore store, string? firstChoice, string? secondChoice, ProblemStart? problem, Texts t)
    {
        var ids = store.ListIds();
        string first, second;
        var missing = new List<Note>();
        if (firstChoice is not null && secondChoice is not null)
        {
            (first, second) = (Find(ids, firstChoice, t), Find(ids, secondChoice, t));
        }
        else
        {
            if (ids.Count < 2) throw new UsageException(t.Format("compare.needTwo", ids.Count));
            (first, second) = (ids[1], ids[0]);
            if (problem is { } start)
            {
                var (id, quality) = store.FindBaseline(start);
                first = id!;
                if (first == second) throw new UsageException(t["compare.same"]);
                if (quality != Baseline.Good)
                    missing.Add(new Note(quality == Baseline.TooRecent ? "missing.tooRecent" : "missing.shortMargin", SnapshotStore.TimeOf(first)));
            }
        }

        var before = Load(store, first, t);
        var after = Load(store, second, t);
        var (low, high) = string.CompareOrdinal(first, second) < 0 ? (first, second) : (second, first);
        var between = new List<Snapshot>();
        foreach (var id in ids.Where(id => string.CompareOrdinal(id, low) > 0 && string.CompareOrdinal(id, high) < 0))
        {
            // They only make dates more precise: a damaged one is not worth stopping for.
            try { between.Add(store.Load(id)); }
            catch (SnapshotFormatException) { }
        }
        return Report.Compare(before, after, between, problem, missing);
    }

    private static string Find(IReadOnlyList<string> ids, string text, Texts t)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= ids.Count) return ids[n - 1];
        return ids.FirstOrDefault(id => id.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? throw new UsageException(t.Format("error.unknownSnapshot", text));
    }

    private static Snapshot Load(SnapshotStore store, string id, Texts t)
    {
        try { return store.Load(id); }
        catch (SnapshotFormatException e)
        {
            throw new UsageException(e.Newer ? t.Format("error.newer", id) : t.Format("error.unreadable", id, e.Message));
        }
    }

    private static int Print(Report report, Options o, Texts t)
    {
        if (o.Anonymous) report = Redactor.Apply(report);
        if (o.Json) Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions(SnapshotStore.Json) { WriteIndented = true }));
        else ReportPrinter.Print(report, o.ShowHidden, t);
        return Ok;
    }

    private static int Save(Options o, Texts t, Func<Report> build)
    {
        var path = o.Out ?? Path.GetFullPath($"pc-what-changed-{DateTime.Now:yyyy-MM-dd-HHmmss}.html");
        // Never replace a file of the user.
        if (File.Exists(path)) throw new UsageException(t.Format("report.exists", path));
        var report = build();
        if (o.Anonymous) report = Redactor.Apply(report);
        using (var file = new StreamWriter(new FileStream(path, FileMode.CreateNew), new UTF8Encoding(false)))
            file.Write(HtmlReport.Write(report, t, o.Anonymous, o.ShowHidden));
        Console.WriteLine(t.Format("report.saved", path));
        return Ok;
    }
}

internal static class ReportPrinter
{
    public static void Print(Report r, bool showHidden, Texts t)
    {
        if (r.FromHistory) Console.WriteLine($"{t["report.historyTitle"]}. {t["report.historyBody"]}");
        Console.WriteLine(t.Format("compare.title", t.Date(r.From), t.Date(r.To)));
        if (r.DifferentMachines) Console.WriteLine(t["compare.machines"]);
        Console.WriteLine(r.Changes.Count == 0 ? t["compare.nothing"] : t.Format("compare.count", r.Changes.Count));
        if (r.Changes.Count > 0) Console.WriteLine(t["report.intro"]);

        foreach (var level in r.Changes.GroupBy(c => c.Level))
        {
            Title($"{t.LevelName(level.Key)} ({level.Count()})".ToUpper(t.Culture));
            foreach (var ranked in level) PrintChange(ranked, r.FromHistory, t);
        }
        if (r.Signs.Count > 0)
        {
            Title(t["report.signs"]);
            foreach (var s in r.Signs)
                Console.WriteLine($"  ! {t["sign." + s.Kind]}{(s.Detail.Length > 0 ? $" : {s.Detail}" : "")} ({t.Format("report.times", s.Count)}, {t.Format("report.lastOn", t.Date(s.Last))})");
        }
        if (r.Missing.Count + r.NotComparable.Count > 0)
        {
            Title(t["report.missing"]);
            foreach (var note in r.Missing) Console.WriteLine($"  ? {t.Note(note)}");
            foreach (var u in r.NotComparable) Console.WriteLine($"  ? {t.Unknown(u)}");
        }
        if (r.Hidden.Count == 0) return;
        if (!showHidden)
        {
            Console.WriteLine();
            Console.WriteLine(t.Format("compare.hidden", r.Hidden.Count));
            return;
        }
        Title(t["compare.hiddenTitle"]);
        foreach (var h in r.Hidden) Console.WriteLine($"  . {t.Event(h.Change, r.FromHistory)} : {h.Change.Name} ({t["hidden." + h.Reason]})");
    }

    private static void Title(string text)
    {
        Console.WriteLine();
        Console.WriteLine(text);
    }

    private static void PrintChange(RankedChange ranked, bool fromHistory, Texts t)
    {
        var change = ranked.Change;
        var sign = change.Kind switch { ChangeKind.Added => '+', ChangeKind.Removed => '-', _ => '~' };
        Console.WriteLine($"  {sign} {change.Name}");
        Console.WriteLine($"      {t.Event(change, fromHistory)}, {t.Moment(ranked.When)}");
        Console.WriteLine($"      {t.Reason(ranked)}");
        foreach (var f in change.Fields)
            Console.WriteLine($"        {t["field." + f.Field]} : {t.Value(f.Field, f.Before)} -> {t.Value(f.Field, f.After)}");
        if (change.Kind == ChangeKind.Modified) return;
        foreach (var (name, value) in t.Details(change)) Console.WriteLine($"        {name} : {value}");
    }
}
