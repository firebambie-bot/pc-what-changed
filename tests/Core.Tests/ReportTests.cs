using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public class ReportTests
{
    private static Report WithProgram(string name, params (string, string)[] props) => Report.Compare(
        Make.Snapshot(Make.Day1, Make.Source(Sources.Programs)),
        Make.Snapshot(Make.Day2, Make.Source(Sources.Programs, Make.Item("p", name, props))), [], null);

    [Theory]
    [InlineData("fr", "À vérifier d&#x27;abord")]
    [InlineData("en", "Check first")]
    public void The_report_is_one_file_without_script_or_link(string language, string expected)
    {
        var html = HtmlReport.Write(WithProgram("PuTTY"), new Texts(language), anonymous: false);
        Assert.Contains("PuTTY", html);
        Assert.Contains(expected, html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("http", html.Replace("http-equiv", ""));
        // No text key may reach the reader.
        Assert.DoesNotMatch(@">(?:report|reason|level|event|field|value|missing|when|hidden|unknown)\.\w", html);
    }

    [Fact]
    public void A_name_cannot_inject_html()
    {
        var html = HtmlReport.Write(WithProgram("<img src=x onerror=alert(1)>", ("publisher", "\"><b>x")), new Texts("en"), anonymous: false);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<b>", html);
    }

    [Fact]
    public void An_anonymous_report_hides_who_and_where()
    {
        var after = Make.Snapshot(Make.Day2,
            Make.Source(Sources.Startup, Make.Item("user:Run:a", "a", ("command", @"C:\Users\Ana Maria\a.exe --host 192.168.1.20 --pc BUREAU-01 --as ana"))),
            Make.Source(Sources.Network, Make.Item("adapter:1", "Wi-Fi", ("manualDns", "10.0.0.53, fe80::1ff:fe23:4567:890a"))),
            Make.Source(Sources.Programs, Make.Item("p", "Banana Tool", ("version", "10.0.0.1"))),
            Make.Source(Sources.Tasks, Make.Item(@"\Sync-S-1-5-21-111-222-333-1001", "Sync-S-1-5-21-111-222-333-1001")));
        after = after with { Machine = after.Machine with { Name = "BUREAU-01", User = @"BUREAU-01\ana" } };
        var before = Make.Snapshot(Make.Day1, Sources.All.Select(s => Make.Source(s)).ToArray()) with { Machine = after.Machine };
        var html = HtmlReport.Write(Redactor.Apply(Report.Compare(before, after, [], null)), new Texts("en"), anonymous: true);
        foreach (var secret in (string[])["Maria", "192.168", "BUREAU", "10.0.0.53", "fe80", "111-222", "as ana"]) Assert.DoesNotContain(secret, html);
        Assert.Contains("Banana Tool", html);
        Assert.Contains("10.0.0.1", html); // a version, not an address
    }

    private static LogEvent Event(string provider, int id, int day, params (string, string)[] data) =>
        new(provider, id, Make.Day1.AddDays(day), data.ToDictionary(d => d.Item1, d => d.Item2));

    private static LogEvent Msi(int id, int day, string name, string version) =>
        Event("MsiInstaller", id, day, ("0", name), ("1", version), ("3", "0"), ("4", "Maker"));

    private static Report Rebuild(Snapshot now, params LogEvent[] events) =>
        History.Build(now, Make.Day1, null, events, [new LogCoverage("System", Make.Day1.AddDays(3), null), new LogCoverage("Other", null, "denied")]);

    [Fact]
    public void History_tells_an_upgrade_from_an_uninstallation()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Programs, Make.Item("a", "Tool 2.0", ("version", "2.0"))));
        var r = Rebuild(now, Msi(1034, 1, "Tool 1.0", "1.0"), Msi(1033, 1, "Tool 2.0", "2.0"), Msi(1034, 2, "Gone 1.0", "1.0"));
        Assert.Equal(["Gone 1.0", "Tool 2.0"], r.Changes.Select(c => c.Change.Name).Order());
        Assert.Equal(ChangeKind.Removed, r.Changes.Single(c => c.Change.Name == "Gone 1.0").Change.Kind);
    }

    [Fact]
    public void History_uses_installation_dates_and_counts_undated_programs()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Programs,
            Make.Item("a", "Recent", ("installDate", "20260112")), Make.Item("b", "Old", ("installDate", "20200101")), Make.Item("c", "Undated")));
        var r = Rebuild(now);
        Assert.Equal("Recent", Assert.Single(r.Changes).Change.Name);
        Assert.Equal(1, r.Missing.Single(n => n.Key == "missing.undatedPrograms").Args[0]);
    }

    [Fact]
    public void History_shows_updates_that_windows_lists_as_installed_but_not_definitions()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Updates,
            Make.Item("cbs:KB5000001", "KB5000001", ("kb", "KB5000001")),
            Make.Item("history:KB5000001", "Update (KB5000001)", ("kb", "KB5000001"), ("date", "2026-01-12T00:00:00Z")),
            Make.Item("history:KB2267602", "Definitions", ("kb", "KB2267602"), ("date", "2026-01-12T00:00:00Z"))));
        var r = Rebuild(now);
        Assert.Equal("Update (KB5000001)", Assert.Single(r.Changes).Change.Name);
        Assert.Single(r.Hidden);
    }

    [Fact]
    public void History_shows_new_services_and_disabled_ones()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Services, Make.Item("Spooler", "Print Spooler", ("start", "disabled"))));
        var r = Rebuild(now,
            Event("Service Control Manager", 7045, 1, ("ServiceName", "vgk"), ("ImagePath", @"C:\x\vgk.sys")),
            Event("Service Control Manager", 7040, 1, ("param1", "Spouleur"), ("param2", "Démarrage automatique"), ("param3", "Désactivé"), ("param4", "Spooler")));
        Assert.Equal("serviceDisabled", r.Changes.Single(c => c.Change.Source == Sources.Services).Reason);
        Assert.Equal("kernelDriverAdded", r.Changes.Single(c => c.Change.Source == Sources.Drivers).Reason);
    }

    [Fact]
    public void History_names_the_device_of_a_driver()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Drivers, Make.Item("device:x", "RTX 4060", ("company", "NVIDIA"), ("version", "2.0"))));
        (string, string)[] data = [("DriverProvider", "NVIDIA"), ("DriverVersion", "2.0"), ("DriverName", "oem1.inf"), ("ClassGuid", "{4d36e968-e325-11ce-bfc1-08002be10318}")];
        var r = Rebuild(now, Event("Microsoft-Windows-Kernel-PnP", 400, 1, data), Event("Microsoft-Windows-Kernel-PnP", 400, 2, data));
        Assert.Equal(("RTX 4060", Level.CheckFirst), Assert.Single(r.Changes) is var c ? (c.Change.Name, c.Level) : default);
    }

    [Fact]
    public void History_says_what_is_missing()
    {
        var keys = Rebuild(Make.Snapshot(Make.Day2)).Missing.Select(n => n.Key);
        Assert.Equal(["missing.never", "missing.logShort", "missing.logUnreadable"], keys);
    }

    [Fact]
    public void Signs_of_trouble_are_counted_and_are_not_changes()
    {
        var crash = ("0", "game.exe");
        var r = Rebuild(Make.Snapshot(Make.Day2), Event("Application Error", 1000, 1, crash), Event("Application Error", 1000, 2, crash));
        Assert.Empty(r.Changes);
        var sign = Assert.Single(r.Signs);
        Assert.Equal(("appCrash", "game.exe", 2), (sign.Kind, sign.Detail, sign.Count));
    }

    [Fact]
    public void History_completes_a_comparison_without_repeating_it()
    {
        var first = Make.Snapshot(Make.Day1.AddDays(3), Make.Source(Sources.Programs, Make.Item("a", "Early", ("installDate", "20260111"))));
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Programs,
            Make.Item("a", "Early", ("installDate", "20260111")), Make.Item("b", "Late", ("installDate", "20260114"))));
        var combined = Report.Combine(Rebuild(now), Report.Compare(first, now, [], null));
        Assert.Equal([("Early", true), ("Late", false)], combined.Changes.Select(c => (c.Change.Name, c.FromHistory)).Order());
        Assert.Equal(Make.Day1, combined.From);
        Assert.False(combined.FromHistory);
        Assert.Contains(combined.Missing, n => n.Key == "missing.beforeFirst");
    }

    // The cases below come from the report of a real gaming PC.

    private static readonly (string, string)[] Gpu = [("DriverProvider", "AMD"), ("DriverVersion", "32.0"), ("ClassGuid", "{4d36e968-e325-11ce-bfc1-08002be10318}")];

    [Fact]
    public void A_driver_package_is_listed_once_for_its_most_important_part()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Drivers,
            Make.Item("device:x", "Radeon", ("company", "AMD"), ("version", "32.0")), Make.Item("kernel:amduw23g", "amduw23g", ("kind", "kernel"), ("company", "AMD"))));
        const string pnp = "Microsoft-Windows-Kernel-PnP";
        var r = Rebuild(now,
            Event(pnp, 400, 1, ("DriverProvider", "AMD"), ("DriverVersion", "32.0"), ("DriverName", "oem2.inf"), ("ClassGuid", "{5c4c3332-344d-483c-8739-259e934c9cc8}")),
            Event(pnp, 400, 1, [.. Gpu, ("DriverName", "oem1.inf")]),
            Event("Service Control Manager", 7045, 1, ("ServiceName", "amduw23g"), ("ImagePath", @"\SystemRoot\System32\DriverStore\FileRepository\u1.inf_amd64_x\amdkmdag.sys")));
        Assert.Equal(("Radeon", "driverSensitive"), Assert.Single(r.Changes) is var c ? (c.Change.Name, c.Reason) : default);
    }

    [Fact]
    public void A_driver_set_up_at_each_start_is_dated_from_the_first_time()
    {
        LogEvent Load(int day) => Event("Service Control Manager", 7045, day, ("ServiceName", "HWiNFO"), ("ImagePath", @"C:\WINDOWS\TEMP\HWiNFO.sys"));
        var change = Assert.Single(Rebuild(Make.Snapshot(Make.Day2), Load(1), Load(2), Load(3)).Changes);
        Assert.Equal((Level.Possible, "driverReloaded", Make.Day1.AddDays(1)), (change.Level, change.Reason, change.When.From));
        Assert.Equal("kernelDriverAdded", Assert.Single(Rebuild(Make.Snapshot(Make.Day2), Load(1)).Changes).Reason);
    }

    [Fact]
    public void A_masked_driver_name_is_replaced_by_its_file() =>
        Assert.Equal("CorsairLLAccess64.sys", Assert.Single(Rebuild(Make.Snapshot(Make.Day2), Event("Service Control Manager", 7045, 1,
            ("ServiceName", "***"), ("ImagePath", @"C:\Program Files\Corsair\CorsairLLAccess64.sys"))).Changes).Change.Name);

    [Fact]
    public void A_new_service_is_not_listed_a_second_time_as_modified()
    {
        var now = Make.Snapshot(Make.Day2, Make.Source(Sources.Services, Make.Item("SvcKey", "Svc", ("start", "auto"))));
        var r = Rebuild(now, Event("Service Control Manager", 7045, 1, ("ServiceName", "Svc"), ("ImagePath", @"C:\x\svc.exe")),
            Event("Service Control Manager", 7040, 1, ("param1", "Svc"), ("param2", "Démarrage automatique"), ("param3", "Démarrage à la demande"), ("param4", "SvcKey")));
        Assert.Equal("serviceAdded", Assert.Single(r.Changes).Reason);
    }

    [Fact]
    public void Serious_failures_come_before_the_changes_in_the_report()
    {
        var r = Rebuild(Make.Snapshot(Make.Day2), Event("Microsoft-Windows-WER-SystemErrorReporting", 1001, 1, ("param1", "0x0000009f (0x3, 0x0)")),
            Event("Application Error", 1000, 1, ("0", "game.exe")));
        var html = HtmlReport.Write(r, Texts.For("en"), anonymous: false);
        var box = html.IndexOf("Windows recorded serious failures", StringComparison.Ordinal);
        Assert.InRange(box, 1, html.IndexOf("id=\"first\"", StringComparison.Ordinal));
        Assert.DoesNotContain("game.exe", html[box..html.IndexOf("id=\"first\"", StringComparison.Ordinal)]);
    }
}
