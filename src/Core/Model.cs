namespace PcWhatChanged.Core;

/// <summary>Stable identifiers of the data sources. They are written to disk: never rename one.</summary>
public static class Sources
{
    public const string Programs = "programs";
    public const string StoreApps = "storeApps";
    public const string Updates = "updates";
    public const string Drivers = "drivers";
    public const string Services = "services";
    public const string Startup = "startup";
    public const string Tasks = "tasks";
    public const string Disks = "disks";
    public const string Network = "network";
    public const string Hardware = "hardware";

    public static readonly IReadOnlyList<string> All =
        [Programs, StoreApps, Updates, Drivers, Services, Startup, Tasks, Disks, Network, Hardware];
}

public enum SourceStatus { Ok, Partial, Failed, TimedOut }

/// <summary>One thing found on the PC. Values are language-neutral codes, never translated text.</summary>
public sealed record Item(string Key, string Name, SortedDictionary<string, string> Props)
{
    public string? Get(string prop) => Props.GetValueOrDefault(prop);
}

/// <summary>
/// Part of a source that could not be read. Every item whose key starts with <paramref name="KeyPrefix"/>
/// is unknown, which is not the same as absent.
/// </summary>
public sealed record Gap(string KeyPrefix, string Reason);

public sealed record SourceResult
{
    public required string Source { get; init; }
    public required SourceStatus Status { get; init; }
    /// <summary>Raised when a collector starts to record other properties, so old snapshots stay comparable.</summary>
    public int CollectorVersion { get; init; } = 1;
    public long DurationMs { get; init; }
    /// <summary>True when Windows silently hides some items of this source from a non-administrator.</summary>
    public bool LimitedByRights { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<Gap> Gaps { get; init; } = [];
    public IReadOnlyList<Item> Items { get; init; } = [];
}

public sealed record MachineInfo
{
    public required string Name { get; init; }
    public required string User { get; init; }
    public bool Elevated { get; init; }
    /// <summary>For example 26100.4349.</summary>
    public required string OsBuild { get; init; }
}

public sealed record Snapshot
{
    public const int CurrentSchema = 1;

    public int SchemaVersion { get; init; } = CurrentSchema;
    public required string Id { get; init; }
    public required DateTimeOffset TakenAt { get; init; }
    public required string ToolVersion { get; init; }
    public long DurationMs { get; init; }
    public required MachineInfo Machine { get; init; }
    public required IReadOnlyList<SourceResult> Sources { get; init; }
}
