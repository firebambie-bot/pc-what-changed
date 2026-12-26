using System.Globalization;
using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

/// <summary>One event from Windows' logs. <paramref name="Data"/> holds its values, by name and by position ("0", "1"...).</summary>
public sealed record LogEvent(string Provider, int Id, DateTimeOffset Time, IReadOnlyDictionary<string, string> Data)
{
    public string this[string name] => Data.GetValueOrDefault(name) ?? "";
}

/// <param name="Name">Name of the log.</param>
/// <param name="Oldest">Date of its oldest event, null when it is empty.</param>
/// <param name="Error">Why it could not be read.</param>
public sealed record LogCoverage(string Name, DateTimeOffset? Oldest, string? Error);

/// <summary>
/// Rebuilds what it can from the traces that Windows keeps, when no earlier snapshot exists.
/// The result is always incomplete, and the report says how.
/// </summary>
public static partial class History
{
    /// <summary>Property of a driver that an application sets up again each time it starts. Its value is the number of times.</summary>
    public const string Reloaded = "reloaded";
    private const int ReloadedFrom = 3;

    public static readonly TimeSpan DefaultPeriod = TimeSpan.FromDays(30);

    [GeneratedRegex(@"\.sys\b", RegexOptions.IgnoreCase)]
    private static partial Regex DriverFile();

    public static Report Build(Snapshot now, DateTimeOffset from, ProblemStart? problem, IReadOnlyList<LogEvent> events, IReadOnlyList<LogCoverage> logs)
    {
        var found = new List<(Change Change, When When)>();
        events = events.Where(e => e.Time >= from).OrderBy(e => e.Time).ToList();

        Programs(now, from, events, found);
        Updates(now, from, found);
        Services(now, events, found);
        Drivers(now, events, found);

        var context = new NoiseContext(now with { TakenAt = from, Sources = [] }, now, found.Select(f => f.Change).ToList());
        var hidden = new List<HiddenChange>();
        var ranked = new List<RankedChange>();
        foreach (var (change, when) in found)
        {
            if (NoiseRules.ReasonToHide(change, context) is { } reason) hidden.Add(new(change, reason));
            else ranked.Add(Ranking.Rank(change, when, problem) with { FromHistory = true });
        }

        return new Report
        {
            FromHistory = true,
            From = from,
            To = now.TakenAt,
            Problem = problem,
            Machines = [now.Machine],
            ToolVersion = now.ToolVersion,
            Changes = Report.Sort(ranked, latestFirst: true),
            Hidden = hidden,
            NotComparable = now.Sources
                .Where(s => s.Source is Sources.Programs or Sources.Updates && s.Status != SourceStatus.Ok)
                .Select(s => new NotComparable(s.Source, null, s.Status == SourceStatus.Partial ? "partlyUnreadable" : "afterUnreadable")).ToList(),
            Missing = Missing(now, from, logs),
            Signs = Signs(events),
        };
    }

    private static IEnumerable<Item> Items(Snapshot now, string source) => now.Sources.FirstOrDefault(s => s.Source == source)?.Items ?? [];

    private static Item Made(string key, string name, params (string Prop, string? Value)[] props) => new(key, name,
        new SortedDictionary<string, string>(props.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Prop, p => p.Value!), StringComparer.Ordinal));

    private static Change Added(string source, Item item) => new() { Source = source, Kind = ChangeKind.Added, Name = item.Name, After = item };

    private static void Programs(Snapshot now, DateTimeOffset from, IReadOnlyList<LogEvent> events, List<(Change, When)> found)
    {
        const int installed = 1033, removed = 1034;
        var last = new Dictionary<string, LogEvent>();
        // Only the last event counts: an upgrade removes the old version, then installs the new one.
        foreach (var e in events.Where(e => e.Provider == "MsiInstaller" && e.Id is installed or removed && e["3"] is "0" or "3010" && e["0"].Length > 0))
            last[Comparer.SimpleName(e["0"])] = e;
        var current = Items(now, Sources.Programs).ToList();
        var names = current.Select(i => Comparer.SimpleName(i.Name)).ToHashSet();

        foreach (var e in last.Values.Where(e => e.Id == removed && !names.Contains(Comparer.SimpleName(e["0"]))))
        {
            var item = Made("msi:" + e["0"], e["0"], ("version", e["1"]), ("publisher", e["4"]));
            found.Add((new Change { Source = Sources.Programs, Kind = ChangeKind.Removed, Name = item.Name, Before = item }, When.At(e.Time)));
        }
        foreach (var item in current)
        {
            var change = Added(Sources.Programs, item);
            if (last.TryGetValue(Comparer.SimpleName(item.Name), out var e) && e.Id == installed) found.Add((change, When.At(e.Time)));
            else if (Dating.OwnDate(change) is { } day && day.To > from && day.From <= now.TakenAt) found.Add((change, day));
        }
    }

    private static void Updates(Snapshot now, DateTimeOffset from, List<(Change, When)> found)
    {
        foreach (var item in Items(now, Sources.Updates).Where(i => i.Key.StartsWith("history:", StringComparison.Ordinal)))
        {
            var change = Added(Sources.Updates, item);
            if (Dating.OwnDate(change) is { } when && when.To >= from) found.Add((change, when));
        }
    }

    private static void Services(Snapshot now, IReadOnlyList<LogEvent> events, List<(Change, When)> found)
    {
        var fromServiceManager = events.Where(e => e.Provider == "Service Control Manager").ToList();
        foreach (var group in fromServiceManager.Where(e => e.Id == 7045 && e["ServiceName"].Length > 0).GroupBy(e => e["ServiceName"], StringComparer.OrdinalIgnoreCase))
        {
            var path = group.Last()["ImagePath"];
            var isDriver = DriverFile().IsMatch(path);
            var reloaded = isDriver && group.Count() >= ReloadedFrom;
            // The first time is the closest to the moment when it really came.
            var e = reloaded ? group.First() : group.Last();
            // The device it belongs to is already listed, under a readable name.
            var company = Items(now, Sources.Drivers).FirstOrDefault(i => i.Key.StartsWith("kernel:", StringComparison.Ordinal) && string.Equals(i.Name, group.Key, StringComparison.OrdinalIgnoreCase))?.Get("company");
            if (isDriver && path.Contains(@"\DriverStore\FileRepository\", StringComparison.OrdinalIgnoreCase)
                && company is not null && events.Any(d => IsDeviceSetup(d) && d["DriverProvider"] == company)) continue;
            // A long name can look like a secret. The file name is then easier to recognise than a mask.
            var name = group.Key.Contains(SecretMasker.Mask, StringComparison.Ordinal) && path.Length > 0 ? path.Trim('"').Split('\\')[^1] : group.Key;
            var item = isDriver
                ? Made("kernel:" + group.Key, name, ("kind", "kernel"), ("path", path),
                    ("company", company), (Reloaded, reloaded ? group.Count().ToString(CultureInfo.InvariantCulture) : null))
                : Made(group.Key, name, ("path", path));
            found.Add((Added(isDriver ? Sources.Drivers : Sources.Services, item), When.At(e.Time)));
        }

        var added = fromServiceManager.Where(e => e.Id == 7045).Select(e => e["ServiceName"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var services = Items(now, Sources.Services).ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var group in fromServiceManager.Where(e => e.Id == 7040).GroupBy(e => e["param4"].Length > 0 ? e["param4"] : e["param1"], StringComparer.OrdinalIgnoreCase))
        {
            // Windows writes the modes in its own language. The end state is taken from the PC itself.
            var (first, last) = (group.First(), group.Last());
            if (first["param2"] == last["param3"] || !services.TryGetValue(group.Key, out var service)) continue;
            // A new service is listed once. The event of its creation gives its display name.
            if (added.Contains(service.Key) || added.Contains(service.Name)) continue;
            var before = Made(service.Key, service.Name, ("start", first["param2"]));
            found.Add((new Change
            {
                Source = Sources.Services, Kind = ChangeKind.Modified, Name = service.Name, Before = before, After = service,
                Fields = [new FieldChange("start", first["param2"], service.Get("start"))],
            }, When.At(last.Time)));
        }
    }

    private static bool IsDeviceSetup(LogEvent e) => e.Provider == "Microsoft-Windows-Kernel-PnP" && e.Id == 400
        && e["DriverProvider"].Length > 0 && !e["DriverProvider"].StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);

    // Windows logs a line each time it sets up a device, even with the driver it already had.
    private static void Drivers(Snapshot now, IReadOnlyList<LogEvent> events, List<(Change, When)> found)
    {
        var listed = new Dictionary<string, int>();
        foreach (var group in events.Where(IsDeviceSetup).GroupBy(e => (Inf: e["DriverName"].ToLowerInvariant(), Version: e["DriverVersion"])))
        {
            var e = group.First();
            // The log only knows the driver file. The devices that use it now have a readable name.
            var devices = Items(now, Sources.Drivers).Where(i => i.Get("company") == e["DriverProvider"] && i.Get("version") == e["DriverVersion"])
                .Select(i => i.Name).Distinct().Take(3).ToList();
            var name = devices.Count > 0 ? string.Join(", ", devices) : $"{e["DriverProvider"]} ({e["DriverName"]})";
            var change = Added(Sources.Drivers, Made($"device:{e["ClassGuid"]}|{name}", name,
                ("kind", "device"), ("version", e["DriverVersion"]), ("company", e["DriverProvider"])));
            // One package holds several driver files. It is listed once, for its most important part.
            var package = $"{name}|{e["DriverVersion"]}";
            if (!listed.TryGetValue(package, out var at))
            {
                listed[package] = found.Count;
                found.Add((change, When.At(e.Time)));
            }
            else if (Ranking.Rank(change, default!, null).Level < Ranking.Rank(found[at].Item1, default!, null).Level) found[at] = (change, found[at].Item2);
        }
    }

    private static List<Note> Missing(Snapshot now, DateTimeOffset from, IReadOnlyList<LogCoverage> logs)
    {
        var notes = new List<Note> { new("missing.never") };
        var undated = Items(now, Sources.Programs).Count(i => i.Get("installDate") is null);
        if (undated > 0) notes.Add(new("missing.undatedPrograms", undated));
        foreach (var log in logs)
        {
            if (log.Error is not null) notes.Add(new("missing.logUnreadable", log.Name, log.Error));
            else if (log.Oldest is null) notes.Add(new("missing.logEmpty", log.Name));
            else if (log.Oldest > from) notes.Add(new("missing.logShort", log.Name, log.Oldest));
        }
        return notes;
    }

    private static List<Sign> Signs(IReadOnlyList<LogEvent> events)
    {
        (string Kind, string Detail)? Read(LogEvent e) => (e.Provider, e.Id) switch
        {
            ("Microsoft-Windows-WER-SystemErrorReporting", 1001) => ("blueScreen", e["param1"].Split(' ')[0]),
            ("Microsoft-Windows-Kernel-Power", 41) => ("suddenStop", ""),
            ("disk", 7) => ("badBlock", e["0"]),
            ("Microsoft-Windows-WHEA-Logger", 18) => ("hardwareError", ""),
            ("Microsoft-Windows-WindowsUpdateClient", 20) => ("updateFailed", $"{e["updateTitle"]} {e["errorCode"]}".Trim()),
            ("Application Error", 1000) => ("appCrash", e["0"]),
            ("Application Hang", 1002) => ("appHang", e["0"]),
            _ => null,
        };

        string[] order = ["blueScreen", "suddenStop", "hardwareError", "badBlock", "updateFailed", "appCrash", "appHang"];
        return events.Select(e => (Event: e, Sign: Read(e))).Where(x => x.Sign is not null)
            .GroupBy(x => x.Sign!.Value)
            .Select(g => new Sign(g.Key.Kind, g.Key.Detail, g.First().Event.Time, g.Last().Event.Time, g.Count()))
            .OrderBy(s => Array.IndexOf(order, s.Kind)).ThenByDescending(s => s.Count)
            .Take(20).ToList();
    }
}
