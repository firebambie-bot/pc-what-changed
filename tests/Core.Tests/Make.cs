using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

/// <summary>Short ways to write snapshots in tests.</summary>
internal static class Make
{
    public static readonly DateTimeOffset Day1 = new(2026, 1, 10, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset Day2 = Day1.AddDays(5);

    public static Item Item(string key, string name, params (string, string)[] props) =>
        new(key, name, new SortedDictionary<string, string>(props.ToDictionary(p => p.Item1, p => p.Item2), StringComparer.Ordinal));

    public static SourceResult Source(string source, params Item[] items) =>
        new() { Source = source, Status = SourceStatus.Ok, Items = items };

    public static Snapshot Snapshot(DateTimeOffset at, params SourceResult[] sources) => new()
    {
        Id = at.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'"),
        TakenAt = at,
        ToolVersion = "test",
        Machine = new MachineInfo { Name = "PC", User = @"PC\ana", OsBuild = "26100.1000" },
        Sources = sources,
    };

    public static Snapshot On(this Snapshot s, string build) => s with { Machine = s.Machine with { OsBuild = build } };

    /// <summary>Compares one source between two days.</summary>
    public static Comparison Compare(string source, Item[] before, Item[] after, string oldBuild = "26100.1000", string newBuild = "26100.1000") =>
        Comparer.Compare(Snapshot(Day1, Source(source, before)).On(oldBuild), Snapshot(Day2, Source(source, after)).On(newBuild));
}
