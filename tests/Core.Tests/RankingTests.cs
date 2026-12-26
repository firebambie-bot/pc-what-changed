using System.Text.RegularExpressions;
using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public class RankingTests
{
    private const string Display = "{4d36e968-e325-11ce-bfc1-08002be10318}", Printer = "{4d36e979-e325-11ce-bfc1-08002be10318}";
    private static readonly When SomeTime = new(Make.Day1, Make.Day2);

    private static Change Added(string source, string key, string name, params (string, string)[] props) =>
        new() { Source = source, Kind = ChangeKind.Added, Name = name, After = Make.Item(key, name, props) };

    private static Change Removed(string source, string key, string name) =>
        new() { Source = source, Kind = ChangeKind.Removed, Name = name, Before = Make.Item(key, name) };

    private static Change Modified(string source, string key, string name, string field, string before, string after, params (string, string)[] props) => new()
    {
        Source = source, Kind = ChangeKind.Modified, Name = name,
        Before = Make.Item(key, name, [(field, before), .. props]), After = Make.Item(key, name, [(field, after), .. props]),
        Fields = [new FieldChange(field, before, after)],
    };

    public static TheoryData<string, Level, string> Rules => new()
    {
        { "gpu driver", Level.CheckFirst, "driverSensitive" },
        { "printer driver", Level.Possible, "driverOther" },
        { "microsoft driver", Level.Unlikely, "driverMicrosoft" },
        { "new kernel driver", Level.CheckFirst, "kernelDriverAdded" },
        { "program", Level.Possible, "programAdded" },
        { "vpn", Level.CheckFirst, "deepTool" },
        { "browser update", Level.Unlikely, "selfUpdating" },
        { "browser installed", Level.Possible, "programAdded" },
        { "runtime removed", Level.CheckFirst, "runtimeRemoved" },
        { "runtime added", Level.Unlikely, "runtime" },
        { "store app", Level.Unlikely, "storeApp" },
        { "monthly update", Level.Possible, "windowsUpdate" },
        { "new windows", Level.CheckFirst, "newWindowsVersion" },
        { "new build", Level.Possible, "windowsUpdate" },
        { "service disabled", Level.CheckFirst, "serviceDisabled" },
        { "service manual", Level.Possible, "serviceStart" },
        { "service path", Level.CheckFirst, "serviceRedirected" },
        { "startup added", Level.Possible, "startupAdded" },
        { "startup disabled", Level.Unlikely, "startupRemoved" },
        { "shell", Level.CheckFirst, "winlogon" },
        { "task added", Level.Possible, "taskActive" },
        { "task updater", Level.Unlikely, "taskUpdater" },
        { "disk full", Level.CheckFirst, "diskAlmostFull" },
        { "disk fuller", Level.Possible, "diskFuller" },
        { "disk emptier", Level.Unlikely, "diskEmptier" },
        { "dns", Level.CheckFirst, "networkSettings" },
        { "less memory", Level.CheckFirst, "hardwareLost" },
        { "bios", Level.CheckFirst, "bios" },
    };

    private static Change Case(string name) => name switch
    {
        "gpu driver" => Modified(Sources.Drivers, $"device:{Display}|N|GPU", "GPU", "version", "1", "2", ("kind", "device"), ("company", "NVIDIA")),
        "printer driver" => Added(Sources.Drivers, $"device:{Printer}|H|P", "P", ("kind", "device"), ("company", "HP")),
        "microsoft driver" => Added(Sources.Drivers, $"device:{Display}|M|B", "B", ("kind", "device"), ("company", "Microsoft")),
        "new kernel driver" => Added(Sources.Drivers, "kernel:vgk", "vgk", ("kind", "kernel"), ("company", "Riot")),
        "program" => Added(Sources.Programs, "p", "PuTTY"),
        "vpn" => Added(Sources.Programs, "p", "SuperVPN 3"),
        "browser update" => Modified(Sources.Programs, "p", "Google Chrome", "version", "1", "2"),
        "browser installed" => Added(Sources.Programs, "p", "Google Chrome"),
        "runtime removed" => Removed(Sources.Programs, "p", "Microsoft Visual C++ 2015-2022 Redistributable (x64)"),
        "runtime added" => Added(Sources.Programs, "p", "Microsoft Windows Desktop Runtime - 8.0.11 (x64)"),
        "store app" => Modified(Sources.StoreApps, "user:a", "a", "version", "1", "2"),
        "monthly update" => Added(Sources.Updates, "cbs:KB5000001", "KB5000001"),
        "new windows" => Modified(Sources.Updates, "windows", "Windows", "build", "22631.1", "26100.1"),
        "new build" => Modified(Sources.Updates, "windows", "Windows", "build", "26100.1", "26100.2"),
        "service disabled" => Modified(Sources.Services, "s", "s", "start", "auto", "disabled"),
        "service manual" => Modified(Sources.Services, "s", "s", "start", "auto", "manual"),
        "service path" => Modified(Sources.Services, "s", "s", "path", "a", "b"),
        "startup added" => Added(Sources.Startup, "user:Run:a", "a"),
        "startup disabled" => Modified(Sources.Startup, "user:Run:a", "a", "enabled", "true", "false"),
        "shell" => Modified(Sources.Startup, "machine:winlogon:Shell", "Shell", "command", "explorer.exe", "x.exe"),
        "task added" => Added(Sources.Tasks, @"\a", "a"),
        "task updater" => Added(Sources.Tasks, @"\GoogleUpdater", "GoogleUpdater"),
        "disk full" => Modified(Sources.Disks, "C:", "C:", "freeBytes", "300", "50", ("totalBytes", "1000")),
        "disk fuller" => Modified(Sources.Disks, "C:", "C:", "freeBytes", "900", "500", ("totalBytes", "1000")),
        "disk emptier" => Modified(Sources.Disks, "C:", "C:", "freeBytes", "20", "50", ("totalBytes", "1000")),
        "dns" => Modified(Sources.Network, "adapter:1", "Wi-Fi", "manualDns", "1.1.1.1", "9.9.9.9"),
        "less memory" => Modified(Sources.Hardware, "memory", "RAM", "totalBytes", "16", "8"),
        "bios" => Modified(Sources.Hardware, "bios", "BIOS", "version", "1", "2"),
        _ => throw new ArgumentException(name),
    };

    [Theory, MemberData(nameof(Rules))]
    public void Each_rule_gives_its_level_and_reason(string name, Level level, string reason)
    {
        var r = Ranking.Rank(Case(name), SomeTime, null);
        Assert.Equal((level, reason), (r.Level, r.Reason));
    }

    private static ProblemStart Since(string date) => ProblemStart.TryParse(date, out var p) ? p : throw new ArgumentException(date);
    private static When On(string date) => When.Day(DateTime.Parse(date));

    [Fact]
    public void Just_before_the_problem_a_possible_change_moves_up()
    {
        var r = Ranking.Rank(Case("program"), On("2026-01-19"), Since("2026-01-20"));
        Assert.Equal((Level.CheckFirst, Timing.JustBefore), (r.Level, r.Timing));
        Assert.Equal(Level.CheckFirst, Ranking.Rank(Case("program"), On("2026-01-20"), Since("2026-01-20")).Level);
    }

    [Fact]
    public void Only_the_day_before_moves_a_change_up() =>
        Assert.Equal(Level.Possible, Ranking.Rank(Case("program"), On("2026-01-17"), Since("2026-01-20")).Level);

    [Fact]
    public void What_is_risky_by_nature_comes_before_what_only_has_the_right_date()
    {
        var problem = Since("2026-01-20");
        var sorted = Report.Sort([
            Ranking.Rank(Case("program"), On("2026-01-19"), problem),
            Ranking.Rank(Case("bios"), On("2026-01-05"), problem),
            Ranking.Rank(Case("gpu driver"), On("2026-01-19"), problem)]);
        Assert.Equal(["GPU", "BIOS", "PuTTY"], sorted.Select(r => r.Change.Name));
    }

    [Fact]
    public void Long_before_the_problem_the_level_does_not_move() =>
        Assert.Equal(Level.Possible, Ranking.Rank(Case("program"), On("2026-01-05"), Since("2026-01-20")).Level);

    [Fact]
    public void An_unlikely_change_stays_unlikely_just_before_the_problem() =>
        Assert.Equal(Level.Unlikely, Ranking.Rank(Case("browser update"), On("2026-01-19"), Since("2026-01-20")).Level);

    [Fact]
    public void After_the_problem_even_a_driver_is_unlikely()
    {
        var r = Ranking.Rank(Case("gpu driver"), On("2026-01-22"), Since("2026-01-20"));
        Assert.Equal((Level.Unlikely, "afterProblem"), (r.Level, r.Reason));
    }

    [Fact]
    public void A_change_that_may_be_older_than_the_problem_is_not_dismissed()
    {
        var wide = new When(On("2026-01-10").From, On("2026-01-25").To);
        Assert.Equal(Level.CheckFirst, Ranking.Rank(Case("gpu driver"), wide, Since("2026-01-20")).Level);
    }

    [Fact]
    public void Snapshots_in_between_tell_when_a_change_happened()
    {
        Snapshot At(int day, params Item[] items) => Make.Snapshot(Make.Day1.AddDays(day), Make.Source(Sources.Services, items));
        var item = Make.Item("s", "s");
        var report = Report.Compare(At(0), At(4, item), [At(1), At(2, item), At(3, item)], null);
        Assert.Equal(new When(Make.Day1.AddDays(1), Make.Day1.AddDays(2)), Assert.Single(report.Changes).When);
    }

    [Fact]
    public void An_unreadable_snapshot_in_between_does_not_give_a_false_date()
    {
        var item = Make.Item("s", "s");
        var failed = Make.Snapshot(Make.Day1.AddDays(1), new SourceResult { Source = Sources.Services, Status = SourceStatus.Failed });
        var report = Report.Compare(Make.Snapshot(Make.Day1, Make.Source(Sources.Services)), Make.Snapshot(Make.Day2, Make.Source(Sources.Services, item)), [failed], null);
        Assert.Equal(new When(Make.Day1, Make.Day2), Assert.Single(report.Changes).When);
    }

    [Fact]
    public void Most_useful_changes_come_first()
    {
        var sorted = Report.Sort(new[] { "store app", "program", "gpu driver" }.Select(n => Ranking.Rank(Case(n), SomeTime, null)));
        Assert.Equal([Level.CheckFirst, Level.Possible, Level.Unlikely], sorted.Select(r => r.Level));
    }

    [Fact]
    public void Every_reason_used_in_the_code_has_a_text()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Directory.Build.props"))) root = Path.GetDirectoryName(root)!;
        var reasons = Regex.Matches(File.ReadAllText(Path.Combine(root, "src/Core/Ranking.cs")), @"Level\.\w+, ""(\w+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.True(reasons.Count > 30);
        Assert.All(reasons, r => Assert.Contains("reason." + r, Texts.All.Keys));
        Assert.All(from s in Sources.All from k in new[] { "added", "removed", "modified" } select $"event.{s}.{k}", k => Assert.Contains(k, Texts.All.Keys));
    }

    [Fact]
    public void No_text_claims_a_certain_cause() => Assert.All(
        Texts.All.Where(t => t.Key.StartsWith("reason.")),
        t => Assert.DoesNotMatch("(?i)est la cause|responsable|is the cause|caused by|causé par", t.Value.Fr + t.Value.En));
}
