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

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var languageAt = Array.IndexOf(args, "--lang");
        var t = Texts.For(languageAt >= 0 && languageAt + 1 < args.Length ? args[languageAt + 1] : null);
        try
        {
            return Run(args, t);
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

    private static int Run(string[] args, Texts t)
    {
        var words = new List<string>();
        string? since = null;
        var directory = SnapshotStore.DefaultDirectory;
        var keep = SnapshotStore.DefaultKeep;
        var json = false;
        var showHidden = false;

        for (var i = 0; i < args.Length; i++)
        {
            string Next() => ++i < args.Length ? args[i] : throw new UsageException(t.Format("error.usage", args[^1]));
            switch (args[i])
            {
                case "--json": json = true; break;
                case "--show-hidden": showHidden = true; break;
                case "--since": since = Next(); break;
                case "--data-dir": directory = Path.GetFullPath(Next()); break;
                case "--lang": Next(); break;
                case "--keep":
                    if (!int.TryParse(Next(), CultureInfo.InvariantCulture, out keep) || keep < 2) throw new UsageException(t.Format("error.usage", $"--keep {args[i]}"));
                    break;
                case "-h" or "--help" or "/?": words.Insert(0, "help"); break;
                case ['-', ..]: throw new UsageException(t.Format("error.usage", args[i]));
                default: words.Add(args[i]); break;
            }
        }

        var store = new SnapshotStore(directory);
        switch (words)
        {
            case [] or ["help", ..]: Console.WriteLine(t["help"]); return Ok;
            case ["snapshot"]: return Take(store, keep, t);
            case ["list"]: return List(store, t);
            case ["compare"] or ["compare", _, _] when since is null || words.Count == 1:
                return Compare(store, words.Skip(1).ToArray(), since, json, showHidden, t);
            default: throw new UsageException(t.Format("error.usage", string.Join(' ', words)));
        }
    }

    private static int Take(SnapshotStore store, int keep, Texts t)
    {
        Console.WriteLine(t["snapshot.running"]);
        var snapshot = SnapshotTaker.Take(store.NewId);
        var deleted = store.Save(snapshot, keep);
        foreach (var source in snapshot.Sources)
        {
            Console.WriteLine($"  {t["source." + source.Source],-24} {t[StatusKey(source.Status)],-14} {t.Format("snapshot.items", source.Items.Count),-14} {source.DurationMs / 1000.0:N1} s");
            if (source.Error is not null) Console.WriteLine($"      {source.Error}");
            if (source.Gaps.Count > 0)
                Console.WriteLine("      " + t.Format("snapshot.gaps", source.Gaps.Count, string.Join(", ", source.Gaps.Take(3).Select(g => $"{g.KeyPrefix} [{g.Reason}]")) + (source.Gaps.Count > 3 ? "..." : "")));
        }
        if (!snapshot.Machine.Elevated) Console.WriteLine(t["snapshot.notElevated"]);
        Console.WriteLine(t.Format("snapshot.done", snapshot.Id, snapshot.DurationMs / 1000.0));
        if (deleted > 0) Console.WriteLine(t.Format("snapshot.deleted", deleted, keep));
        return Ok;
    }

    private static string StatusKey(SourceStatus status) => "status." + JsonNamingPolicy.CamelCase.ConvertName(status.ToString());

    private static int List(SnapshotStore store, Texts t)
    {
        var ids = store.ListIds();
        if (ids.Count == 0) Console.WriteLine(t["list.empty"]);
        foreach (var (id, n) in ids.Select((id, n) => (id, n + 1)))
            Console.WriteLine($"{n,4}  {t.Date(SnapshotStore.TimeOf(id)),-20}  {id}");
        Console.WriteLine(t.Format("list.folder", store.Directory));
        return Ok;
    }

    private static int Compare(SnapshotStore store, string[] chosen, string? since, bool json, bool showHidden, Texts t)
    {
        var ids = store.ListIds();
        string first, second;
        string? warning = null;
        if (chosen.Length == 2)
        {
            (first, second) = (Find(ids, chosen[0], t), Find(ids, chosen[1], t));
        }
        else
        {
            if (ids.Count < 2) throw new UsageException(t.Format("compare.needTwo", ids.Count));
            (first, second) = (ids[1], ids[0]);
            if (since is not null)
            {
                var when = ParseDate(since, t);
                var (id, exact) = store.FindBefore(when);
                first = id!;
                if (!exact) warning = t.Format("compare.tooRecent", t.Date(when), t.Date(SnapshotStore.TimeOf(first)));
                if (first == second) throw new UsageException(t["compare.same"]);
            }
        }

        var before = Load(store, first, t);
        var after = Load(store, second, t);
        if (before is null || after is null) return Failure;
        var result = Comparer.Compare(before, after);
        if (warning is not null) Console.Error.WriteLine(warning);
        if (json) Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions(SnapshotStore.Json) { WriteIndented = true }));
        else ComparisonPrinter.Print(result, showHidden, t);
        return Ok;
    }

    private static string Find(IReadOnlyList<string> ids, string text, Texts t)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= ids.Count) return ids[n - 1];
        return ids.FirstOrDefault(id => id.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? throw new UsageException(t.Format("error.unknownSnapshot", text));
    }

    private static DateTimeOffset ParseDate(string text, Texts t)
    {
        string[] formats = ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm"];
        return DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date : throw new UsageException(t.Format("error.date", text));
    }

    private static Snapshot? Load(SnapshotStore store, string id, Texts t)
    {
        try { return store.Load(id); }
        catch (SnapshotFormatException e)
        {
            Console.Error.WriteLine(e.Newer ? t.Format("error.newer", id) : t.Format("error.unreadable", id, e.Message));
            return null;
        }
    }
}

internal static class ComparisonPrinter
{
    public static void Print(Comparison c, bool showHidden, Texts t)
    {
        Console.WriteLine(t.Format("compare.title", t.Date(c.From), t.Date(c.To)));
        if (c.DifferentMachines) Console.WriteLine(t["compare.machines"]);
        Console.WriteLine(c.Changes.Count == 0 ? t["compare.nothing"] : t.Format("compare.count", c.Changes.Count));

        foreach (var group in c.Changes.GroupBy(x => x.Source))
        {
            Console.WriteLine();
            Console.WriteLine(t["source." + group.Key]);
            foreach (var change in group.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) PrintChange(change, t, "");
        }
        if (c.NotComparable.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine(t["compare.unknown"]);
            foreach (var u in c.NotComparable)
                Console.WriteLine($"  ? {t["source." + u.Source]}{(u.Name is null ? "" : $" / {u.Name}")} : {t["unknown." + u.Reason]}");
        }
        if (c.Hidden.Count == 0) return;
        Console.WriteLine();
        if (!showHidden)
        {
            Console.WriteLine(t.Format("compare.hidden", c.Hidden.Count));
            return;
        }
        Console.WriteLine(t["compare.hiddenTitle"]);
        foreach (var h in c.Hidden) PrintChange(h.Change, t, $" ({t["source." + h.Change.Source]} : {t["hidden." + h.Reason]})");
    }

    private static void PrintChange(Change change, Texts t, string suffix)
    {
        var (sign, word) = change.Kind switch
        {
            ChangeKind.Added => ('+', "kind.added"),
            ChangeKind.Removed => ('-', "kind.removed"),
            _ => ('~', "kind.modified"),
        };
        Console.WriteLine($"  {sign} {t[word],-9} {change.Name}{suffix}");
        if (change.Kind == ChangeKind.Modified)
        {
            foreach (var f in change.Fields)
                Console.WriteLine($"        {t["field." + f.Field]} : {t.Value(f.Field, f.Before)} -> {t.Value(f.Field, f.After)}");
            return;
        }
        var item = change.After ?? change.Before!;
        foreach (var field in (string[])["version", "publisher", "company", "start", "command", "action", "path"])
            if (item.Get(field) is { } value) Console.WriteLine($"        {t["field." + field]} : {t.Value(field, value)}");
    }
}
