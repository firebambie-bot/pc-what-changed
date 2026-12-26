using System.IO.Compression;
using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public sealed class SnapshotStoreTests : IDisposable
{
    private readonly SnapshotStore _store = new(Path.Combine(Path.GetTempPath(), "pcwc-" + Guid.NewGuid().ToString("N")));

    public void Dispose()
    {
        if (Directory.Exists(_store.Directory)) Directory.Delete(_store.Directory, recursive: true);
    }

    [Fact]
    public void A_snapshot_read_back_is_equal_to_the_original()
    {
        var original = Make.Snapshot(Make.Day1,
            Make.Source(Sources.Programs, Make.Item("k", "Éditeur « test »", ("version", "1.0"))) with { Status = SourceStatus.Partial, Gaps = [new Gap("x", "denied")] });
        _store.Save(original);
        var copy = _store.Load(original.Id);
        Assert.Equal(original.TakenAt, copy.TakenAt);
        Assert.Equal("Éditeur « test »", copy.Sources[0].Items[0].Name);
        Assert.Equal(original.Sources[0].Gaps, copy.Sources[0].Gaps);
        var r = Comparer.Compare(original, copy);
        Assert.Empty(r.Changes);
        Assert.Empty(r.Hidden);
    }

    [Fact]
    public void Only_the_oldest_snapshots_are_deleted_and_nothing_else()
    {
        Directory.CreateDirectory(_store.Directory);
        var mine = Path.Combine(_store.Directory, "notes.json.gz");
        File.WriteAllText(mine, "x");
        for (var day = 0; day < 5; day++) _store.Save(Make.Snapshot(Make.Day1.AddDays(day)), keep: 3);
        Assert.Equal(["20260114T090000Z", "20260113T090000Z", "20260112T090000Z"], _store.ListIds());
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public void Two_snapshots_in_the_same_second_get_two_identifiers()
    {
        _store.Save(Make.Snapshot(Make.Day1));
        Assert.Equal("20260110T090001Z", _store.NewId(Make.Day1));
    }

    [Fact]
    public void A_newer_format_is_refused_clearly()
    {
        _store.Save(Make.Snapshot(Make.Day1) with { SchemaVersion = 99 });
        Assert.True(Assert.Throws<SnapshotFormatException>(() => _store.Load("20260110T090000Z")).Newer);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void A_damaged_file_is_refused_clearly(string content)
    {
        Directory.CreateDirectory(_store.Directory);
        using (var gzip = new GZipStream(File.Create(_store.PathOf("20260110T090000Z")), CompressionLevel.Fastest))
        using (var writer = new StreamWriter(gzip))
            writer.Write(content);
        Assert.Throws<SnapshotFormatException>(() => _store.Load("20260110T090000Z"));
    }

    [Fact]
    public void The_baseline_leaves_some_days_before_the_problem()
    {
        for (var day = 0; day < 10; day++) _store.Save(Make.Snapshot(Make.Day1.AddDays(day)));
        static ProblemStart Problem(double day) => new(Make.Day1.AddDays(day), Make.Day1.AddDays(day));
        Assert.Equal(("20260115T090000Z", Baseline.Good), _store.FindBaseline(Problem(8.5)));
        Assert.Equal(("20260110T090000Z", Baseline.ShortMargin), _store.FindBaseline(Problem(1.5)));
        Assert.Equal(("20260110T090000Z", Baseline.TooRecent), _store.FindBaseline(Problem(-9)));
    }
}
