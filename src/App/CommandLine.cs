using System.Globalization;
using System.Text;
using System.Text.Json;
using PcWhatChanged.Collect;
using PcWhatChanged.Core;

namespace PcWhatChanged.App;

internal static class CommandLine
{
    private const int Ok = 0, Usage = 1, Failure = 2;

    internal sealed class Options
    {
        public List<string> Words { get; } = [];
        public ProblemStart? Problem { get; set; }
        public string Directory { get; set; } = SnapshotStore.DefaultDirectory;
        public int Keep { get; set; } = SnapshotStore.DefaultKeep;
        public string? Out { get; set; }
        public bool Quiet { get; set; }
        public bool Json { get; set; }
        public bool ShowHidden { get; set; }
        public bool Anonymous { get; set; }
        public bool History { get; set; }
        public string? Language { get; set; }
    }

    public static int Main(string[] args)
    {
        var t = Texts.For(LanguageIn(args));
        try
        {
            return Run(Parse(args, t), t);
        }
        catch (UserException e)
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

    private static string? LanguageIn(string[] args)
    {
        var at = Array.IndexOf(args, "--lang");
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    internal static Options Parse(string[] args, Texts t)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => ++i < args.Length ? args[i] : throw new UserException(t.Format("error.usage", args[^1]));
            switch (args[i])
            {
                case "--json": o.Json = true; break;
                case "--show-hidden": o.ShowHidden = true; break;
                case "--anonymous": o.Anonymous = true; break;
                // For the daily task: nobody is there to read.
                case "--quiet": o.Quiet = true; break;
                case "--history": o.History = true; break;
                case "--since":
                    o.Problem = ProblemStart.TryParse(Next(), out var start) ? start : throw new UserException(t.Format("error.date", args[i]));
                    break;
                case "--out": o.Out = Path.GetFullPath(Next()); break;
                case "--data-dir": o.Directory = Path.GetFullPath(Next()); break;
                case "--lang": o.Language = Next(); break;
                case "--keep":
                    if (!int.TryParse(Next(), CultureInfo.InvariantCulture, out var keep) || keep < 2) throw new UserException(t.Format("error.usage", $"--keep {args[i]}"));
                    o.Keep = keep;
                    break;
                case "-h" or "--help" or "/?": o.Words.Insert(0, "help"); break;
                case ['-', ..]: throw new UserException(t.Format("error.usage", args[i]));
                default: o.Words.Add(args[i]); break;
            }
        }
        return o;
    }

    private static int Run(Options o, Texts t)
    {
        var work = new Workflow(new SnapshotStore(o.Directory), o.Keep, t);
        switch (o.Words)
        {
            case [] or ["help", ..]: Console.WriteLine(t["help"]); return Ok;
            case ["snapshot"]: Take(work, t, o.Quiet ? SnapshotTaker.UnattendedTimeout : null); return Ok;
            case ["list"]: return List(work.Store, t);
            case ["compare"]: return Print(work.CompareLatest(o.Problem), o, t);
            case ["compare", var a, var b]: return Print(work.Compare(a, b, o.Problem), o, t);
            case ["history"]: return Print(Workflow.History(SnapshotTaker.Take(work.Store.NewId), o.Problem), o, t);
            case ["report"]: return Save(o, t, () =>
            {
                var now = Take(work, t);
                return o.History ? Workflow.History(now, o.Problem) : work.Diagnose(now, o.Problem);
            });
            case ["report", var a, var b] when !o.History: return Save(o, t, () => work.Compare(a, b, o.Problem));
            case ["daily"] or ["daily", "on" or "off"]:
                var daily = new DailyTask(work.Store, o.Keep, t);
                if (o.Words[^1] == "on") daily.TurnOn();
                if (o.Words[^1] == "off") daily.TurnOff();
                Console.WriteLine(DailyTask.Status().Describe(t));
                return Ok;
            default: throw new UserException(t.Format("error.usage", string.Join(' ', o.Words)));
        }
    }

    private static Snapshot Take(Workflow work, Texts t, TimeSpan? sourceTimeout = null)
    {
        Console.WriteLine(t["snapshot.running"]);
        var (snapshot, deleted) = work.TakeSnapshot(sourceTimeout);
        foreach (var source in snapshot.Sources)
        {
            Console.WriteLine($"  {t["source." + source.Source],-24} {t["status." + JsonNamingPolicy.CamelCase.ConvertName(source.Status.ToString())],-14} {t.Format("snapshot.items", source.Items.Count),-14} {(source.DurationMs / 1000.0).ToString("N1", t.Culture)} s");
            if (source.Error is not null) Console.WriteLine($"      {source.Error}");
            if (source.Gaps.Count > 0)
                Console.WriteLine("      " + t.Format("snapshot.gaps", source.Gaps.Count, string.Join(", ", source.Gaps.Take(3).Select(g => $"{g.KeyPrefix} [{g.Reason}]")) + (source.Gaps.Count > 3 ? "..." : "")));
        }
        if (!snapshot.Machine.Elevated) Console.WriteLine(t["snapshot.notElevated"]);
        Console.WriteLine(t.Format("snapshot.done", snapshot.Id, snapshot.DurationMs / 1000.0));
        if (deleted > 0) Console.WriteLine(t.Format("snapshot.deleted", deleted, work.Keep));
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
        if (File.Exists(path)) throw new UserException(t.Format("report.exists", path));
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
            foreach (var ranked in level) PrintChange(ranked, t);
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

    private static void PrintChange(RankedChange ranked, Texts t)
    {
        var change = ranked.Change;
        var sign = change.Kind switch { ChangeKind.Added => '+', ChangeKind.Removed => '-', _ => '~' };
        Console.WriteLine($"  {sign} {change.Name}");
        Console.WriteLine($"      {t.Event(change, ranked.FromHistory)}, {t.Moment(ranked.When)}");
        Console.WriteLine($"      {t.Reason(ranked)}");
        foreach (var f in change.Fields)
            Console.WriteLine($"        {t["field." + f.Field]} : {t.Value(f.Field, f.Before)} -> {t.Value(f.Field, f.After)}");
        if (change.Kind == ChangeKind.Modified) return;
        foreach (var (name, value) in t.Details(change)) Console.WriteLine($"        {name} : {value}");
    }
}
