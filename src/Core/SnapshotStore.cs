using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

public sealed class SnapshotFormatException(string message, bool newer = false) : Exception(message)
{
    /// <summary>The file comes from a more recent version of the tool.</summary>
    public bool Newer { get; } = newer;
}

/// <summary>Reads and writes snapshots as compressed JSON files, one per snapshot.</summary>
public sealed partial class SnapshotStore(string directory)
{
    public const int DefaultKeep = 90;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    // Only files with this exact shape are ever listed or deleted.
    [GeneratedRegex(@"^snapshot-(\d{8}T\d{6}Z)\.json\.gz$")]
    private static partial Regex FileName();

    public string Directory { get; } = directory;

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcWhatChanged", "snapshots");

    /// <summary>Snapshot identifiers, newest first.</summary>
    public IReadOnlyList<string> ListIds()
    {
        if (!System.IO.Directory.Exists(Directory)) return [];
        return System.IO.Directory.EnumerateFiles(Directory)
            .Select(f => FileName().Match(Path.GetFileName(f)))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .OrderDescending(StringComparer.Ordinal)
            .ToList();
    }

    public static DateTimeOffset TimeOf(string id) =>
        DateTimeOffset.ParseExact(id, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    /// <summary>An identifier that no stored snapshot uses yet.</summary>
    public string NewId(DateTimeOffset at)
    {
        for (; ; at = at.AddSeconds(1))
        {
            var id = at.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            if (!File.Exists(PathOf(id))) return id;
        }
    }

    public string PathOf(string id) => Path.Combine(Directory, $"snapshot-{id}.json.gz");

    /// <summary>Saves the snapshot, then deletes the oldest ones beyond <paramref name="keep"/>. Returns how many were deleted.</summary>
    public int Save(Snapshot snapshot, int keep = DefaultKeep)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 2);
        System.IO.Directory.CreateDirectory(Directory);
        var path = PathOf(snapshot.Id);
        var temporary = path + ".tmp";
        using (var file = File.Create(temporary))
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
            JsonSerializer.Serialize(gzip, snapshot, Json);
        File.Move(temporary, path, overwrite: true);

        var old = ListIds().Skip(keep).ToList();
        foreach (var id in old) File.Delete(PathOf(id));
        return old.Count;
    }

    public Snapshot Load(string id)
    {
        try
        {
            using var file = File.OpenRead(PathOf(id));
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var document = JsonDocument.Parse(gzip);
            var schema = document.RootElement.GetProperty("schemaVersion").GetInt32();
            if (schema > Snapshot.CurrentSchema)
                throw new SnapshotFormatException($"schema {schema} > {Snapshot.CurrentSchema}", newer: true);
            // Older schemas will be converted here once a second one exists.
            return document.Deserialize<Snapshot>(Json) ?? throw new SnapshotFormatException("empty");
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new SnapshotFormatException(e.Message);
        }
    }

    /// <summary>
    /// The snapshot to start from when a problem began at <paramref name="problem"/>: the newest one that is
    /// some days older, because the cause may come before the effect. Failing that, the closest one before the
    /// problem, and as a last resort the oldest one.
    /// </summary>
    public (string? Id, Baseline Quality) FindBaseline(ProblemStart problem)
    {
        var ids = ListIds();
        if (ids.FirstOrDefault(id => TimeOf(id) <= problem.From - ProblemStart.Margin) is { } early) return (early, Baseline.Good);
        // The oldest one before the problem leaves the widest margin.
        if (ids.LastOrDefault(id => TimeOf(id) <= problem.From) is { } close) return (close, Baseline.ShortMargin);
        return (ids.LastOrDefault(), Baseline.TooRecent);
    }
}

public enum Baseline { Good, ShortMargin, TooRecent }
