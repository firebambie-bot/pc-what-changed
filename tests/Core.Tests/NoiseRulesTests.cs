using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public class NoiseRulesTests
{
    private static void Hidden(string reason, Comparison r)
    {
        Assert.Empty(r.Changes);
        Assert.Equal(reason, Assert.Single(r.Hidden).Reason);
    }

    private static void Shown(Comparison r)
    {
        Assert.Single(r.Changes);
        Assert.Empty(r.Hidden);
    }

    private static Item Service(string id, string start, string path = @"C:\x\a.exe") => Make.Item(id, id, ("start", start), ("path", path));
    private static Item Disk(double freeGb, double totalGb = 500) => Make.Item("C:", "C:",
        ("freeBytes", ((long)(freeGb * (1L << 30))).ToString()), ("totalBytes", ((long)(totalGb * (1L << 30))).ToString()));

    [Fact]
    public void Antivirus_definitions_are_hidden() => Hidden("routineUpdate",
        Make.Compare(Sources.Updates, [], [Make.Item("history:KB2267602", "Definitions", ("kb", "KB2267602"), ("date", "2026-01-12T00:00:00Z"))]));

    [Fact]
    public void A_real_update_is_shown_once_even_when_two_sources_list_it()
    {
        var r = Make.Compare(Sources.Updates, [],
            [Make.Item("cbs:KB5000001", "KB5000001", ("kb", "KB5000001")), Make.Item("history:KB5000001", "Update (KB5000001)", ("kb", "KB5000001"), ("date", "2026-01-12T00:00:00Z"))]);
        Assert.Single(r.Changes);
        Assert.Equal("duplicate", Assert.Single(r.Hidden).Reason);
    }

    [Fact]
    public void A_replaced_update_is_hidden_when_the_build_goes_up() => Hidden("superseded",
        Make.Compare(Sources.Updates, [Make.Item("cbs:KB5000001", "KB5000001", ("kb", "KB5000001"))], [], newBuild: "26100.2000"));

    [Fact]
    public void An_uninstalled_update_is_shown_when_the_build_goes_down() =>
        Shown(Make.Compare(Sources.Updates, [Make.Item("cbs:KB5000001", "KB5000001", ("kb", "KB5000001"))], [], newBuild: "26100.900"));

    [Fact]
    public void Windows_moving_its_own_service_to_automatic_is_hidden() =>
        Hidden("selfManaged", Make.Compare(Sources.Services, [Service("BITS", "manual")], [Service("BITS", "autoDelayed")]));

    [Fact]
    public void Disabling_windows_update_is_shown() =>
        Shown(Make.Compare(Sources.Services, [Service("wuauserv", "manual")], [Service("wuauserv", "disabled")]));

    [Fact]
    public void A_version_folder_in_a_path_is_hidden() => Hidden("versionInPath", Make.Compare(Sources.Services,
        [Service("WinDefend", "auto", @"C:\Defender\4.18.1.0\MsMpEng.exe")], [Service("WinDefend", "auto", @"C:\Defender\4.18.2.0\MsMpEng.exe")]));

    [Fact]
    public void Another_file_in_a_path_is_shown() => Shown(Make.Compare(Sources.Services,
        [Service("A", "auto", @"C:\A\1.0.0\a.exe")], [Service("A", "auto", @"C:\Temp\1.0.0\a.exe")]));

    [Fact]
    public void Random_identifiers_in_task_names_are_ignored()
    {
        var r = Make.Compare(Sources.Tasks,
            [Make.Item(@"\UpdateCore{11111111-2222-3333-4444-555555555555}", "UpdateCore", ("enabled", "true"))],
            [Make.Item(@"\UpdateCore{99999999-2222-3333-4444-555555555555}", "UpdateCore", ("enabled", "true"))]);
        Assert.Empty(r.Changes);
        Assert.Empty(r.Hidden);
    }

    [Fact]
    public void Update_orchestrator_tasks_are_hidden() =>
        Hidden("selfManaged", Make.Compare(Sources.Tasks, [], [Make.Item(@"\Microsoft\Windows\UpdateOrchestrator\Reboot", "Reboot")]));

    [Fact]
    public void The_print_cleanup_task_that_windows_turns_off_is_hidden()
    {
        const string cleanup = @"\Microsoft\Windows\Printing\PrintJobCleanupTask";
        Hidden("selfManaged", Make.Compare(Sources.Tasks, [Make.Item(cleanup, "x", ("enabled", "true"))], [Make.Item(cleanup, "x", ("enabled", "false"))]));
    }

    [Fact]
    public void A_disabled_windows_task_is_shown() => Shown(Make.Compare(Sources.Tasks,
        [Make.Item(@"\Microsoft\Windows\Defrag\ScheduledDefrag", "ScheduledDefrag", ("enabled", "true"))],
        [Make.Item(@"\Microsoft\Windows\Defrag\ScheduledDefrag", "ScheduledDefrag", ("enabled", "false"))]));

    [Fact]
    public void Microsoft_drivers_follow_the_windows_build()
    {
        Item[] before = [Make.Item("device:usb", "USB", ("company", "Microsoft"), ("version", "10.0.1"))];
        Item[] after = [Make.Item("device:usb", "USB", ("company", "Microsoft"), ("version", "10.0.2"))];
        Hidden("followsWindows", Make.Compare(Sources.Drivers, before, after, newBuild: "26100.2000"));
        Shown(Make.Compare(Sources.Drivers, before, after));
    }

    [Fact]
    public void Another_makers_driver_is_shown_even_with_a_windows_update() => Shown(Make.Compare(Sources.Drivers,
        [Make.Item("device:gpu", "GPU", ("company", "NVIDIA"), ("version", "1.0"))],
        [Make.Item("device:gpu", "GPU", ("company", "NVIDIA"), ("version", "2.0"))], newBuild: "26100.2000"));

    [Theory]
    [InlineData(200, 195, false)]
    [InlineData(200, 189, true)]
    [InlineData(51, 49, true)] // goes below 10 %
    [InlineData(40, 38, false)]
    public void Only_notable_changes_of_free_space_are_shown(double before, double after, bool shown)
    {
        var r = Make.Compare(Sources.Disks, [Disk(before)], [Disk(after)]);
        if (shown) Shown(r);
        else Hidden("smallSpaceChange", r);
    }

    [Fact]
    public void Tiny_changes_of_free_space_are_not_even_counted()
    {
        var r = Make.Compare(Sources.Disks, [Disk(200)], [Disk(199.5)]);
        Assert.Empty(r.Changes);
        Assert.Empty(r.Hidden);
    }

    [Fact]
    public void An_address_given_by_the_router_is_not_a_change() => Assert.Empty(Make.Compare(Sources.Network,
        [Make.Item("adapter:1", "Wi-Fi", ("addressing", "dhcp"), ("addresses", "192.168.1.2"))],
        [Make.Item("adapter:1", "Wi-Fi", ("addressing", "dhcp"), ("addresses", "192.168.1.7"))]).Changes);

    [Fact]
    public void Every_reason_has_a_text_in_both_languages()
    {
        foreach (var reason in (string[])["routineUpdate", "historyOnly", "duplicate", "superseded", "sharedComponent", "versionInPath", "followsWindows", "selfManaged", "smallSpaceChange"])
            Assert.Contains("hidden." + reason, Texts.All.Keys);
        foreach (var reason in (string[])["beforeUnreadable", "afterUnreadable", "otherUser", "fewerRights", "partlyUnreadable"])
            Assert.Contains("unknown." + reason, Texts.All.Keys);
        foreach (var source in Sources.All) Assert.Contains("source." + source, Texts.All.Keys);
        Assert.All(Texts.All.Values, t => Assert.False(string.IsNullOrWhiteSpace(t.Fr) || string.IsNullOrWhiteSpace(t.En)));
    }

    [Theory]
    [InlineData("Mise à jour de la sélection disjointe pour Microsoft Defender Antivirus – 2267602 Ko (version 1.463.493.0) – Canal actuel (large)")]
    [InlineData("Mise à jour pour Microsoft Defender Antivirus plateforme anti-programme malveillant – Ko4052623 (version 4.18.26110.10)")]
    [InlineData("Security Intelligence Update for Microsoft Defender Antivirus - KB2267602 (Version 1.403.1.0)")]
    public void Antivirus_updates_are_hidden_even_when_windows_translates_KB(string title) =>
        Hidden("routineUpdate", Make.Compare(Sources.Updates, [], [Make.Item("history:some-guid", title, ("date", "2026-01-12T00:00:00Z"))]));

    [Fact]
    public void Shared_components_updated_by_the_store_are_hidden() => Hidden("sharedComponent",
        Make.Compare(Sources.Updates, [], [Make.Item("history:x", "9NRZT3Q9R3DL-Microsoft.WindowsAppRuntime.2", ("date", "2026-01-12T00:00:00Z"))]));

    [Fact]
    public void The_disguised_version_of_windows_files_is_not_a_change()
    {
        static Item Driver(string version) => Make.Item("kernel:acpi", "ACPI", ("kind", "kernel"), ("version", version));
        var same = Make.Compare(Sources.Drivers, [Driver("6.2.26100.9818")], [Driver("10.0.26100.9818")]);
        Assert.Empty(same.Changes);
        Assert.Empty(same.Hidden);
        Shown(Make.Compare(Sources.Drivers, [Driver("6.2.26100.9818")], [Driver("10.0.26100.9999")]));
    }

    [Fact]
    public void A_line_that_leaves_the_history_of_windows_is_not_a_change()
    {
        var r = Make.Compare(Sources.Updates, [Make.Item("history:x", "Old update (KB5000001)", ("kb", "KB5000001"))], []);
        Assert.Empty(r.Changes);
        Assert.Empty(r.Hidden);
    }
}
