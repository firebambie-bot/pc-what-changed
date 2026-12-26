using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

public enum ChangeKind { Added, Removed, Modified }

public sealed record FieldChange(string Field, string? Before, string? After);

public sealed record Change
{
    public required string Source { get; init; }
    public required ChangeKind Kind { get; init; }
    public required string Name { get; init; }
    public Item? Before { get; init; }
    public Item? After { get; init; }
    /// <summary>Empty unless <see cref="Kind"/> is Modified.</summary>
    public IReadOnlyList<FieldChange> Fields { get; init; } = [];
}

/// <summary>A change left out of the result because it happens by itself. Kept so the user can check.</summary>
public sealed record HiddenChange(Change Change, string Reason);

/// <summary>Something that one of the two snapshots could not read. Never shown as a change.</summary>
public sealed record NotComparable(string Source, string? Name, string Reason);

public sealed record Comparison
{
    public required DateTimeOffset From { get; init; }
    public required DateTimeOffset To { get; init; }
    /// <summary>The snapshots come from two PCs, so differences are not changes over time.</summary>
    public bool DifferentMachines { get; init; }
    public required IReadOnlyList<Change> Changes { get; init; }
    public required IReadOnlyList<HiddenChange> Hidden { get; init; }
    public required IReadOnlyList<NotComparable> NotComparable { get; init; }
}

public static partial class Comparer
{
    /// <summary>Prefix of the keys of items that belong to the user who took the snapshot.</summary>
    public const string UserScope = "user:";

    // Recorded because they help the reader, but a difference in them is not a change.
    private static readonly HashSet<(string, string)> InformationOnly =
    [
        (Sources.Programs, "installDate"),
        (Sources.Updates, "date"),
        (Sources.Drivers, "date"),
        (Sources.Tasks, "author"),
        (Sources.Network, "addresses"),
        (Sources.Network, "automaticDns"),
    ];

    // Read on a best-effort basis: a missing value means "unknown", not "none".
    private static readonly HashSet<(string, string)> BestEffort =
    [
        (Sources.Drivers, "version"),
        (Sources.Drivers, "company"),
        (Sources.Startup, "command"),
    ];

    [GeneratedRegex(@"\{?[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\}?|S-1-5-21(?:-\d+)+", RegexOptions.IgnoreCase)]
    private static partial Regex GuidOrSid();

    [GeneratedRegex(@"v?\d+(?:\.\d+)+", RegexOptions.IgnoreCase)]
    private static partial Regex VersionNumber();

    // Windows gives "6.2" instead of "10.0" to a program that does not declare that it knows Windows 10, as the first versions of this tool.
    [GeneratedRegex(@"^6\.2\.(?=\d{5}\.)")]
    private static partial Regex DisguisedVersion();

    private static string? RealVersion(string? version) => version is null ? null : DisguisedVersion().Replace(version, "10.0.");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();

    public static string WithoutVersions(string text) => VersionNumber().Replace(text, "#");

    public static Comparison Compare(Snapshot before, Snapshot after)
    {
        if (before.TakenAt > after.TakenAt) (before, after) = (after, before);

        var changes = new List<Change>();
        var unknown = new List<NotComparable>();
        var sameUser = string.Equals(before.Machine.User, after.Machine.User, StringComparison.OrdinalIgnoreCase);

        foreach (var source in Sources.All)
        {
            var b = before.Sources.FirstOrDefault(s => s.Source == source);
            var a = after.Sources.FirstOrDefault(s => s.Source == source);
            // A source that neither version of the tool knows about says nothing.
            if (b is null && a is null) continue;
            if (!Usable(b) || !Usable(a))
            {
                unknown.Add(new(source, null, !Usable(b) ? "beforeUnreadable" : "afterUnreadable"));
                continue;
            }
            CompareSource(b!, a!, sameUser, changes, unknown);
        }

        var context = new NoiseContext(before, after, changes);
        var hidden = new List<HiddenChange>();
        var visible = new List<Change>();
        foreach (var change in changes)
        {
            if (NoiseRules.ReasonToHide(change, context) is { } reason) hidden.Add(new(change, reason));
            else visible.Add(change);
        }

        return new Comparison
        {
            From = before.TakenAt,
            To = after.TakenAt,
            DifferentMachines = !string.Equals(before.Machine.Name, after.Machine.Name, StringComparison.OrdinalIgnoreCase),
            Changes = visible,
            Hidden = hidden,
            NotComparable = unknown,
        };
    }

    private static bool Usable(SourceResult? s) => s is { Status: SourceStatus.Ok or SourceStatus.Partial };

    private static void CompareSource(SourceResult before, SourceResult after, bool sameUser, List<Change> changes, List<NotComparable> unknown)
    {
        var source = before.Source;
        var b = Index(before);
        var a = Index(after);
        var added = new List<Item>();
        var removed = new List<Item>();
        var reported = new HashSet<string>();

        foreach (var (key, item) in a)
        {
            if (b.TryGetValue(key, out var old)) AddModified(old, item);
            else if (WhyUnknown(item, before, after) is { } reason) Unknown(item, reason);
            else added.Add(item);
        }
        foreach (var (key, item) in b)
        {
            if (a.ContainsKey(key)) continue;
            if (WhyUnknown(item, after, before) is { } reason) Unknown(item, reason);
            else removed.Add(item);
        }

        // Windows trims its history: a line that disappears is not a change.
        if (source == Sources.Updates) removed.RemoveAll(i => i.Key.StartsWith("history:", StringComparison.Ordinal));

        // An upgrade often registers the new version under a new key. Show it as one change.
        if (source is Sources.Programs or Sources.Drivers)
        {
            var newByName = added.ToLookup(SimpleName);
            foreach (var group in removed.ToLookup(SimpleName).ToList())
            {
                var candidates = newByName[group.Key].ToList();
                if (group.Count() != 1 || candidates.Count != 1) continue;
                removed.Remove(group.First());
                added.Remove(candidates[0]);
                AddModified(group.First(), candidates[0]);
            }
        }

        changes.AddRange(added.Select(i => new Change { Source = source, Kind = ChangeKind.Added, Name = i.Name, After = i }));
        changes.AddRange(removed.Select(i => new Change { Source = source, Kind = ChangeKind.Removed, Name = i.Name, Before = i }));

        void AddModified(Item old, Item now)
        {
            var fields = new List<FieldChange>();
            foreach (var field in old.Props.Keys.Union(now.Props.Keys).Order(StringComparer.Ordinal))
            {
                if (InformationOnly.Contains((source, field))) continue;
                var (x, y) = (old.Get(field), now.Get(field));
                if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase)) continue;
                if (field == "freeBytes" && NoiseRules.IsNegligibleSpace(x, y)) continue;
                if (source == Sources.Drivers && field == "version" && RealVersion(x) == RealVersion(y)) continue;
                var oneMissing = x is null || y is null;
                if (oneMissing && (BestEffort.Contains((source, field)) || before.CollectorVersion != after.CollectorVersion)) continue;
                fields.Add(new(field, x, y));
            }
            if (fields.Count > 0)
                changes.Add(new Change { Source = source, Kind = ChangeKind.Modified, Name = now.Name, Before = old, After = now, Fields = fields });
        }

        // Why the absence of an item from one side proves nothing.
        string? WhyUnknown(Item item, SourceResult missingFrom, SourceResult presentIn)
        {
            if (!sameUser && item.Key.StartsWith(UserScope, StringComparison.Ordinal)) return "otherUser";
            if (missingFrom.LimitedByRights && !presentIn.LimitedByRights) return "fewerRights";
            if (missingFrom.Gaps.Any(g => item.Key.StartsWith(g.KeyPrefix, StringComparison.OrdinalIgnoreCase))) return "partlyUnreadable";
            return null;
        }

        void Unknown(Item item, string reason)
        {
            // One line per reason is enough: hundreds of names would bury the changes.
            if (reported.Add(reason)) unknown.Add(new(source, reason == "partlyUnreadable" ? item.Name : null, reason));
        }
    }

    /// <summary>Items by comparison key, once the parts that Windows renews by itself are removed from the key.</summary>
    private static Dictionary<string, Item> Index(SourceResult source)
    {
        var index = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in source.Items.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            var key = source.Source switch
            {
                Sources.Tasks => WithoutVersions(GuidOrSid().Replace(item.Key, "{id}")),
                Sources.Services => WithoutVersions(item.Key),
                _ => item.Key,
            };
            var unique = key;
            for (var n = 2; !index.TryAdd(unique, item); n++) unique = $"{key}#{n}";
        }
        return index;
    }

    private static string SimpleName(Item item) => SimpleName(item.Name) + "|" + item.Get("kind");

    /// <summary>A name that stays the same from one version to the next.</summary>
    public static string SimpleName(string name) => Blanks().Replace(WithoutVersions(name), " ").Trim().ToLowerInvariant();
}
