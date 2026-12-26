using System.Globalization;
using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

public enum Level { CheckFirst, Possible, Unlikely }

/// <summary>Where a change stands compared with the start of the problem, when the user gave it.</summary>
public enum Timing { Unknown, JustBefore, AfterProblem }

/// <param name="Reason">Code of a text "reason.*" that explains the level in one sentence.</param>
/// <param name="Raised">Only its date moved the change up, not its nature.</param>
public sealed record RankedChange(Change Change, Level Level, string Reason, Timing Timing, When When, bool Raised = false)
{
    /// <summary>Found in Windows' own history instead of a comparison of two snapshots.</summary>
    public bool FromHistory { get; init; }
}

/// <summary>
/// Sorts changes by how useful it is to check them first. These are fixed, written rules.
/// They never claim that a change is the cause: they only say where to look.
/// </summary>
public static partial class Ranking
{
    // Device classes whose drivers can crash the PC or cut a vital function.
    private static readonly string[] SensitiveDeviceClasses =
    [
        "{4d36e968-e325-11ce-bfc1-08002be10318}", // display
        "{4d36e972-e325-11ce-bfc1-08002be10318}", // network
        "{4d36e96c-e325-11ce-bfc1-08002be10318}", // sound
        "{4d36e96a-e325-11ce-bfc1-08002be10318}", // storage controllers
        "{4d36e97b-e325-11ce-bfc1-08002be10318}", // SCSI, RAID and NVMe
        "{4d36e97d-e325-11ce-bfc1-08002be10318}", // system devices, chipset
        "{36fc9e60-c465-11cf-8056-444553540000}", // USB controllers
        "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", // Bluetooth
        "{f2e7dd72-6468-4e36-b6f1-6488f42c1b52}", // firmware
    ];

    [GeneratedRegex(@"antivirus|anti-virus|internet security|total security|endpoint (?:security|protection)|firewall|vpn|driver (?:booster|updater|easy)|\b(?:pc|registry|system) (?:cleaner|optimizer|tuneup)|ccleaner|\b(?:avast|avg|avira|bitdefender|eset|kaspersky|mcafee|norton|malwarebytes|sophos)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DeepSystemTools();

    [GeneratedRegex(@"visual c\+\+ .*(?:redistributable|runtime)|\.net (?:desktop )?(?:runtime|framework)|windows desktop runtime|asp\.net core|webview2|directx|openal|vulkan", RegexOptions.IgnoreCase)]
    private static partial Regex SharedRuntimes();

    [GeneratedRegex(@"^(?:microsoft edge|google chrome|mozilla (?:firefox|thunderbird|maintenance service)|brave|opera\b|vivaldi|microsoft (?:onedrive|teams)|discord|spotify|steam$|zoom\b|dropbox|google drive|microsoft update health tools)", RegexOptions.IgnoreCase)]
    private static partial Regex SelfUpdating();

    [GeneratedRegex(@"update|upgrade|telemetry", RegexOptions.IgnoreCase)]
    private static partial Regex UpdaterName();

    public static RankedChange Rank(Change change, When when, ProblemStart? problem)
    {
        var (level, reason) = Base(change);
        if (problem is not { } start) return new(change, level, reason, Timing.Unknown, when);
        // The space used on a disk drifts all the time, so its date means nothing.
        if (change.Source == Sources.Disks) return new(change, level, reason, Timing.Unknown, when);
        if (start.IsBefore(when)) return new(change, Level.Unlikely, "afterProblem", Timing.AfterProblem, when);
        if (!start.IsJustAfter(when)) return new(change, level, reason, Timing.Unknown, when);
        return new(change, level == Level.Possible ? Level.CheckFirst : level, reason, Timing.JustBefore, when, Raised: level == Level.Possible);
    }

    private static (Level, string) Base(Change c)
    {
        var item = c.After ?? c.Before!;
        return c.Source switch
        {
            Sources.Programs => Program(c),
            Sources.StoreApps => c.Kind == ChangeKind.Removed ? (Level.Possible, "programRemoved") : (Level.Unlikely, "storeApp"),
            Sources.Updates => Update(c, item),
            Sources.Drivers => Driver(c, item),
            Sources.Services => Service(c, item),
            Sources.Startup => Startup(c, item),
            Sources.Tasks => ScheduledTask(c, item),
            Sources.Disks => Disk(c, item),
            Sources.Network => Network(c),
            Sources.Hardware => Hardware(c, item),
            _ => (Level.Possible, "other"),
        };
    }

    private static bool Changed(Change c, string field) => c.Fields.Any(f => f.Field == field);
    private static bool Became(Change c, string field, string value) => c.Fields.Any(f => f.Field == field && f.After == value);

    private static (Level, string) Program(Change c)
    {
        if (SharedRuntimes().IsMatch(c.Name))
            return c.Kind == ChangeKind.Removed ? (Level.CheckFirst, "runtimeRemoved") : (Level.Unlikely, "runtime");
        if (DeepSystemTools().IsMatch(c.Name))
            return c.Kind == ChangeKind.Modified ? (Level.Possible, "deepTool") : (Level.CheckFirst, "deepTool");
        if (c.Kind == ChangeKind.Modified && SelfUpdating().IsMatch(c.Name)) return (Level.Unlikely, "selfUpdating");
        return (Level.Possible, c.Kind switch
        {
            ChangeKind.Added => "programAdded",
            ChangeKind.Removed => "programRemoved",
            _ => "programModified",
        });
    }

    private static (Level, string) Update(Change c, Item item)
    {
        if (item.Key == "windows")
        {
            var newVersion = Changed(c, "release") || c.Fields.Any(f => f.Field == "build" && f.Before?.Split('.')[0] != f.After?.Split('.')[0]);
            return newVersion ? (Level.CheckFirst, "newWindowsVersion") : (Level.Possible, "windowsUpdate");
        }
        if (UpdateTitle.StorePackage(item.Name) is not null) return (Level.Unlikely, "storeApp");
        return c.Kind == ChangeKind.Removed ? (Level.Possible, "updateRemoved") : (Level.Possible, "windowsUpdate");
    }

    private static (Level, string) Driver(Change c, Item item)
    {
        var fromMicrosoft = (item.Get("company") ?? "").StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
        if (item.Get("kind") == "kernel")
        {
            if (Became(c, "start", "disabled")) return (Level.CheckFirst, "driverDisabled");
            if (fromMicrosoft) return (Level.Unlikely, "driverMicrosoft");
            if (item.Get(History.Reloaded) is not null) return (Level.Possible, "driverReloaded");
            return c.Kind == ChangeKind.Added ? (Level.CheckFirst, "kernelDriverAdded") : (Level.Possible, "kernelDriver");
        }
        if (fromMicrosoft) return (Level.Unlikely, "driverMicrosoft");
        return SensitiveDeviceClasses.Any(g => item.Key.Contains(g, StringComparison.OrdinalIgnoreCase))
            ? (Level.CheckFirst, "driverSensitive")
            : (Level.Possible, "driverOther");
    }

    private static (Level, string) Service(Change c, Item item)
    {
        if (c.Kind != ChangeKind.Modified && UpdaterName().IsMatch(item.Key)) return (Level.Unlikely, "serviceUpdater");
        if (c.Kind == ChangeKind.Added) return (Level.Possible, "serviceAdded");
        if (c.Kind == ChangeKind.Removed) return (Level.Possible, "serviceRemoved");
        if (Became(c, "start", "disabled")) return (Level.CheckFirst, "serviceDisabled");
        if (Changed(c, "path") || Changed(c, "account")) return (Level.CheckFirst, "serviceRedirected");
        return (Level.Possible, "serviceStart");
    }

    private static (Level, string) Startup(Change c, Item item)
    {
        if (item.Key.Contains("winlogon:", StringComparison.Ordinal)) return (Level.CheckFirst, "winlogon");
        if (c.Kind == ChangeKind.Added) return (Level.Possible, "startupAdded");
        if (c.Kind == ChangeKind.Removed || Became(c, "enabled", "false")) return (Level.Unlikely, "startupRemoved");
        return (Level.Possible, "startupModified");
    }

    private static (Level, string) ScheduledTask(Change c, Item item)
    {
        if (Became(c, "enabled", "false")) return (Level.Possible, "taskDisabled");
        if (UpdaterName().IsMatch(item.Name)) return (Level.Unlikely, "taskUpdater");
        if (c.Kind == ChangeKind.Removed) return (Level.Unlikely, "taskRemoved");
        return (Level.Possible, "taskActive");
    }

    private static (Level, string) Disk(Change c, Item item)
    {
        if (c.Kind == ChangeKind.Removed) return (Level.CheckFirst, "diskRemoved");
        if (c.Kind == ChangeKind.Added) return (Level.Unlikely, "diskAdded");
        var free = Number(item, "freeBytes");
        var total = Number(item, "totalBytes");
        var less = free < Number(c.Before!, "freeBytes");
        if (less && total > 0 && (double)free / total < NoiseRules.LowSpaceRatio) return (Level.CheckFirst, "diskAlmostFull");
        if (Changed(c, "totalBytes") || Changed(c, "fileSystem")) return (Level.Possible, "diskLayout");
        return less ? (Level.Possible, "diskFuller") : (Level.Unlikely, "diskEmptier");
    }

    private static (Level, string) Network(Change c)
    {
        if (c.Kind == ChangeKind.Added) return (Level.Possible, "adapterAdded");
        if (c.Kind == ChangeKind.Removed) return (Level.CheckFirst, "adapterRemoved");
        return c.Fields.All(f => f.Field == "adapter") ? (Level.Unlikely, "adapterRenamed") : (Level.CheckFirst, "networkSettings");
    }

    private static (Level, string) Hardware(Change c, Item item)
    {
        if (item.Key == "bios") return (Level.CheckFirst, "bios");
        if (item.Key == "memory" && c.Before is not null && Number(item, "totalBytes") < Number(c.Before, "totalBytes")) return (Level.CheckFirst, "hardwareLost");
        if (c.Kind == ChangeKind.Removed) return (Level.CheckFirst, "hardwareLost");
        return (Level.Possible, "hardware");
    }

    private static long Number(Item item, string prop) => long.TryParse(item.Get(prop), CultureInfo.InvariantCulture, out var n) ? n : 0;
}
