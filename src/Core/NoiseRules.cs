using System.Globalization;

namespace PcWhatChanged.Core;

public sealed class NoiseContext
{
    public NoiseContext(Snapshot before, Snapshot after, IReadOnlyList<Change> changes)
    {
        From = before.TakenAt;
        var (oldBuild, newBuild) = (before.Machine.OsBuild, after.Machine.OsBuild);
        BuildChanged = oldBuild != newBuild;
        BuildIncreased = Version.TryParse(oldBuild, out var x) && Version.TryParse(newBuild, out var y) && y > x;
        FeatureUpdate = oldBuild.Split('.')[0] != newBuild.Split('.')[0];
        KnownUpdates = before.Sources.Where(s => s.Source == Sources.Updates).SelectMany(s => s.Items)
            .Concat(changes.Where(c => c.Source == Sources.Updates && c.Kind == ChangeKind.Added).Select(c => c.After!))
            .Where(i => i.Key.StartsWith("cbs:", StringComparison.Ordinal))
            .Select(i => i.Get("kb")).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public DateTimeOffset From { get; }
    /// <summary>Any Windows update that moved the build number, even a monthly one.</summary>
    public bool BuildChanged { get; }
    public bool BuildIncreased { get; }
    /// <summary>A new Windows version, such as 23H2 to 24H2.</summary>
    public bool FeatureUpdate { get; }
    /// <summary>Updates that Windows lists as installed, now or before.</summary>
    public HashSet<string> KnownUpdates { get; }
}

/// <summary>
/// The written list of changes that happen without anybody doing anything. Each rule returns a reason code.
/// When in doubt a change is shown: hiding the cause of a problem is worse than one line too many.
/// </summary>
public static class NoiseRules
{
    public const long NotableSpaceBytes = 10L << 30;
    public const double LowSpaceRatio = 0.10;

    /// <summary>Free space never stands still. Below 1 GB the difference is not even counted as hidden.</summary>
    public static bool IsNegligibleSpace(string? before, string? after) =>
        long.TryParse(before, CultureInfo.InvariantCulture, out var x) && long.TryParse(after, CultureInfo.InvariantCulture, out var y)
        && Math.Abs(y - x) < 1L << 30;

    // Antivirus definitions, antivirus engine, monthly removal tool.
    private static readonly HashSet<string> RoutineUpdates = new(StringComparer.OrdinalIgnoreCase)
        { "KB2267602", "KB4052623", "KB915597", "KB2310138", "KB2461484", "KB890830", "KB5007651" };

    // Windows itself moves these between manual and automatic. Disabling one is always shown.
    private static readonly HashSet<string> SelfAdjustingServices = new(StringComparer.OrdinalIgnoreCase)
        { "BITS", "TrustedInstaller", "wuauserv", "UsoSvc", "WaaSMedicSvc", "DoSvc", "InstallService", "sppsvc" };

    private static readonly string[] SelfManagedTasks =
    [
        @"\Microsoft\Windows\UpdateOrchestrator\",
        @"\Microsoft\Windows\WindowsUpdate\",
        @"\Microsoft\Windows\WaaSMedic\",
        @"\Microsoft\Windows\Flighting\",
        @"\Microsoft\Windows\InstallService\",
        @"\Microsoft\Windows\SoftwareProtectionPlatform\",
        // Windows turns this one off by itself once it has nothing left to clean.
        @"\Microsoft\Windows\Printing\PrintJobCleanupTask",
    ];

    // Shared libraries that the Store updates for other apps.
    private static readonly string[] SharedPackages =
        ["Microsoft.VCLibs.", "Microsoft.NET.Native.", "Microsoft.UI.Xaml.", "Microsoft.WindowsAppRuntime.", "MicrosoftCorporationII.WinAppRuntime.", "Microsoft.WinAppRuntime."];

    public static string? ReasonToHide(Change c, NoiseContext context)
    {
        var item = c.After ?? c.Before!;
        return c.Source switch
        {
            Sources.Updates => Update(c, item, context),
            Sources.StoreApps when SharedPackages.Any(p => item.Key.Contains(p, StringComparison.OrdinalIgnoreCase)) => "sharedComponent",
            Sources.Drivers => Driver(c, item, context),
            Sources.Services => Service(c, item, context),
            Sources.Startup when OnlyVersionInPath(c, "command") => "versionInPath",
            Sources.Tasks => ScheduledTask(c, item, context),
            Sources.Disks => Disk(c),
            _ => null,
        };
    }

    private static string? Update(Change c, Item item, NoiseContext context)
    {
        // Older snapshots did not recognise the translated numbers.
        var kb = item.Get("kb") ?? UpdateTitle.Kb(item.Name);
        if (UpdateTitle.StorePackage(item.Name) is { } package && SharedPackages.Any(p => package.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return "sharedComponent";
        if (kb is not null && RoutineUpdates.Contains(kb)) return "routineUpdate";
        if (item.Key.StartsWith("history:", StringComparison.Ordinal))
        {
            // Windows trims its history: a line that disappears is not an uninstallation.
            if (c.Kind != ChangeKind.Added) return "historyOnly";
            if (kb is not null && context.KnownUpdates.Contains(kb)) return "duplicate";
            if (DateTimeOffset.TryParse(item.Get("date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) && date < context.From)
                return "historyOnly";
        }
        // A cumulative update takes the place of the previous one.
        if (c.Kind == ChangeKind.Removed && item.Key.StartsWith("cbs:", StringComparison.Ordinal) && context.BuildIncreased) return "superseded";
        return null;
    }

    private static string? Driver(Change c, Item item, NoiseContext context)
    {
        if (item.Key.StartsWith("kernel:MpKsl", StringComparison.OrdinalIgnoreCase)) return "routineUpdate";
        // The antivirus of Windows replaces its own drivers.
        if ((item.Get("path") ?? "").Contains(@"\drivers\wd\", StringComparison.OrdinalIgnoreCase)) return "routineUpdate";
        if (OnlyVersionInPath(c, "path")) return "versionInPath";
        var fromMicrosoft = (item.Get("company") ?? "").StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
        var microsoftUpgrade = c.Kind == ChangeKind.Modified && fromMicrosoft && c.Fields.All(f => f.Field is "version" or "path");
        if (microsoftUpgrade && item.Key.StartsWith("kernel:Wd", StringComparison.OrdinalIgnoreCase)) return "routineUpdate";
        if (microsoftUpgrade && context.BuildChanged) return "followsWindows";
        if (c.Kind != ChangeKind.Modified && fromMicrosoft && context.FeatureUpdate) return "followsWindows";
        return null;
    }

    private static string? Service(Change c, Item item, NoiseContext context)
    {
        if (OnlyVersionInPath(c, "path")) return "versionInPath";
        if (c.Kind == ChangeKind.Modified && SelfAdjustingServices.Contains(item.Key)
            && c.Fields.All(f => f.Field == "start" && f.Before != "disabled" && f.After != "disabled")) return "selfManaged";
        if (c.Kind != ChangeKind.Modified && context.FeatureUpdate && IsWindowsPath(item.Get("path"))) return "followsWindows";
        return null;
    }

    private static string? ScheduledTask(Change c, Item item, NoiseContext context)
    {
        if (item.Key.StartsWith(@"\" + DailyTaskDefinition.NamePrefix, StringComparison.OrdinalIgnoreCase)) return "ownTask";
        if (SelfManagedTasks.Any(p => item.Key.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return "selfManaged";
        if (OnlyVersionInPath(c, "action")) return "versionInPath";
        if (item.Key.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
        {
            if (c.Kind != ChangeKind.Modified && context.FeatureUpdate) return "followsWindows";
            if (c.Kind == ChangeKind.Modified && c.Fields.All(f => f.Field == "triggers")) return "selfManaged";
        }
        return null;
    }

    private static string? Disk(Change c)
    {
        if (c.Kind != ChangeKind.Modified || c.Fields.Any(f => f.Field != "freeBytes")) return null;
        var before = Number(c.Before!, "freeBytes");
        var after = Number(c.After!, "freeBytes");
        var total = Number(c.After!, "totalBytes");
        if (Math.Abs(after - before) >= NotableSpaceBytes) return null;
        var becameLow = total > 0 && (double)after / total < LowSpaceRatio && (double)before / total >= LowSpaceRatio;
        return becameLow ? null : "smallSpaceChange";
    }

    private static long Number(Item item, string prop) => long.TryParse(item.Get(prop), CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static bool OnlyVersionInPath(Change c, string field) =>
        c.Kind == ChangeKind.Modified && c.Fields is [{ Before: { } x, After: { } y } only] && only.Field == field
        && string.Equals(Comparer.WithoutVersions(x), Comparer.WithoutVersions(y), StringComparison.OrdinalIgnoreCase);

    private static bool IsWindowsPath(string? path) =>
        path is not null && path.TrimStart('"').Replace(@"\??\", "").StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase)
        || path?.StartsWith("%SystemRoot%", StringComparison.OrdinalIgnoreCase) == true;
}
