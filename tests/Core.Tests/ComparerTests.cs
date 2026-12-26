using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public class ComparerTests
{
    private static readonly Item Zip = Make.Item("machine64:zip", "Zip Tool 1.0", ("version", "1.0"));

    [Fact]
    public void Identical_snapshots_show_nothing()
    {
        var r = Make.Compare(Sources.Programs, [Zip], [Zip]);
        Assert.Empty(r.Changes);
        Assert.Empty(r.Hidden);
        Assert.Empty(r.NotComparable);
    }

    [Fact]
    public void Added_removed_and_modified_are_told_apart()
    {
        var r = Make.Compare(Sources.Services,
            [Make.Item("Old", "Old"), Make.Item("Spooler", "Print Spooler", ("start", "auto"))],
            [Make.Item("New", "New"), Make.Item("Spooler", "Print Spooler", ("start", "disabled"))]);
        Assert.Equal("New", r.Changes.Single(c => c.Kind == ChangeKind.Added).Name);
        Assert.Equal("Old", r.Changes.Single(c => c.Kind == ChangeKind.Removed).Name);
        var field = Assert.Single(r.Changes.Single(c => c.Kind == ChangeKind.Modified).Fields);
        Assert.Equal(new FieldChange("start", "auto", "disabled"), field);
    }

    [Fact]
    public void Snapshots_are_put_in_date_order()
    {
        var old = Make.Snapshot(Make.Day1, Make.Source(Sources.Programs));
        var recent = Make.Snapshot(Make.Day2, Make.Source(Sources.Programs, Zip));
        Assert.Equal(ChangeKind.Added, Assert.Single(Comparer.Compare(recent, old).Changes).Kind);
    }

    [Fact]
    public void Upgrade_under_a_new_key_is_one_change()
    {
        var r = Make.Compare(Sources.Programs, [Zip], [Make.Item("machine64:{other}", "Zip Tool 2.0", ("version", "2.0"))]);
        var change = Assert.Single(r.Changes);
        Assert.Equal(ChangeKind.Modified, change.Kind);
        Assert.Equal(new FieldChange("version", "1.0", "2.0"), Assert.Single(change.Fields));
    }

    [Fact]
    public void Ambiguous_upgrades_are_not_guessed()
    {
        var r = Make.Compare(Sources.Programs, [Zip],
            [Make.Item("a", "Zip Tool 2.0", ("version", "2.0")), Make.Item("b", "Zip Tool 3.0", ("version", "3.0"))]);
        Assert.Equal(3, r.Changes.Count);
    }

    [Theory]
    [InlineData(SourceStatus.Failed)]
    [InlineData(SourceStatus.TimedOut)]
    public void A_source_that_failed_is_unknown_not_removed(SourceStatus status)
    {
        var failed = new SourceResult { Source = Sources.Programs, Status = status };
        var service = Make.Item("New", "New");
        var r = Comparer.Compare(
            Make.Snapshot(Make.Day1, Make.Source(Sources.Programs, Zip), Make.Source(Sources.Services)),
            Make.Snapshot(Make.Day2, failed, Make.Source(Sources.Services, service)));
        Assert.Equal("New", Assert.Single(r.Changes).Name);
        Assert.Equal(new NotComparable(Sources.Programs, null, "afterUnreadable"), Assert.Single(r.NotComparable));
    }

    [Fact]
    public void An_item_that_became_unreadable_is_not_removed()
    {
        var after = Make.Source(Sources.Services) with { Status = SourceStatus.Partial, Gaps = [new Gap("Secure", "denied")] };
        var r = Comparer.Compare(
            Make.Snapshot(Make.Day1, Make.Source(Sources.Services, Make.Item("Secure", "Secure"), Make.Item("Gone", "Gone"))),
            Make.Snapshot(Make.Day2, after));
        Assert.Equal("Gone", Assert.Single(r.Changes).Name);
        Assert.Equal("Secure", Assert.Single(r.NotComparable).Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Items_that_only_an_administrator_sees_are_not_changes(bool administratorFirst)
    {
        var task = Make.Item(@"\Secret", "Secret");
        var full = Make.Source(Sources.Tasks, task);
        var limited = Make.Source(Sources.Tasks) with { LimitedByRights = true };
        var r = Comparer.Compare(
            Make.Snapshot(Make.Day1, administratorFirst ? full : limited),
            Make.Snapshot(Make.Day2, administratorFirst ? limited : full));
        Assert.Empty(r.Changes);
        Assert.Equal("fewerRights", Assert.Single(r.NotComparable).Reason);
    }

    [Fact]
    public void Personal_items_of_two_users_are_not_compared()
    {
        var before = Make.Snapshot(Make.Day1, Make.Source(Sources.Startup, Make.Item("user:Run:a", "a"), Make.Item("machine:Run64:b", "b")));
        var after = Make.Snapshot(Make.Day2, Make.Source(Sources.Startup));
        after = after with { Machine = after.Machine with { User = @"PC\bob" } };
        var r = Comparer.Compare(before, after);
        Assert.Equal("b", Assert.Single(r.Changes).Name);
        Assert.Equal("otherUser", Assert.Single(r.NotComparable).Reason);
    }

    [Fact]
    public void A_property_recorded_only_by_a_newer_version_of_the_tool_is_not_a_change()
    {
        var before = Make.Snapshot(Make.Day1, Make.Source(Sources.Programs, Zip));
        var after = Make.Snapshot(Make.Day2, Make.Source(Sources.Programs, Make.Item(Zip.Key, Zip.Name, ("version", "1.0"), ("newProperty", "x"))) with { CollectorVersion = 2 });
        Assert.Empty(Comparer.Compare(before, after).Changes);
    }

    [Fact]
    public void Two_different_machines_are_flagged()
    {
        var after = Make.Snapshot(Make.Day2);
        Assert.True(Comparer.Compare(Make.Snapshot(Make.Day1), after with { Machine = after.Machine with { Name = "OTHER" } }).DifferentMachines);
    }
}
