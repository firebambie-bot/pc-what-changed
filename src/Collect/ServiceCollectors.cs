using System.Diagnostics;
using Microsoft.Win32;

namespace PcWhatChanged.Collect;

internal static class ServiceCollector
{
    public const string Root = @"SYSTEM\CurrentControlSet\Services";

    public static void Read(Reading reading)
    {
        using var root = Registry64.Machine.OpenSubKey(Root) ?? throw new InvalidOperationException(Root);
        root.EachSubKeyInParallel(reading, id => id, (id, key) =>
        {
            if (key.GetValue("Type") is not int type) return;
            const int ownOrSharedProcess = 0x30, perUserInstance = 0x80;
            // Per-user copies get a new random name at each sign-in. Their template is kept.
            if ((type & ownOrSharedProcess) == 0 || (type & perUserInstance) != 0) return;
            reading.Add(id, Registry64.Readable(key.Text("DisplayName")) ?? id,
                ("start", StartMode(key)),
                ("path", key.Text("ImagePath")),
                ("account", key.Text("ObjectName")));
        });
    }

    public static string? StartMode(RegistryKey key) => key.GetValue("Start") switch
    {
        0 => "boot",
        1 => "system",
        2 => key.GetValue("DelayedAutostart") is 1 ? "autoDelayed" : "auto",
        3 => "manual",
        4 => "disabled",
        _ => null,
    };
}

internal static class DriverCollector
{
    private const string Classes = @"SYSTEM\CurrentControlSet\Control\Class";

    public static void Read(Reading reading)
    {
        reading.Part("device:", () => Devices(reading));
        reading.Part("kernel:", () => KernelDrivers(reading));
    }

    private static void Devices(Reading reading)
    {
        var found = new Dictionary<string, (string Name, string? Company, string? Date, SortedSet<string> Versions)>(StringComparer.OrdinalIgnoreCase);
        using var root = Registry64.Machine.OpenSubKey(Classes) ?? throw new InvalidOperationException(Classes);
        root.EachSubKey(reading, id => "device:" + id, (classId, classKey) =>
        {
            foreach (var number in classKey.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)))
            {
                using var key = classKey.OpenSubKey(number);
                if (key?.Text("DriverDesc") is not { } description || key.Text("DriverVersion") is not { } version) continue;
                var company = Registry64.Readable(key.Text("ProviderName"));
                var name = Registry64.Readable(description) ?? description;
                var id = $"device:{classId}|{company}|{name}";
                if (!found.TryGetValue(id, out var driver))
                    found[id] = driver = (name, company, key.Text("DriverDate"), new(StringComparer.Ordinal));
                driver.Versions.Add(version);
            }
        });
        foreach (var (id, d) in found)
            reading.Add(id, d.Name, ("kind", "device"), ("company", d.Company), ("date", d.Date), ("version", string.Join(", ", d.Versions)));
    }

    // Antivirus, anti-cheat, VPN and virtual machines install drivers that belong to no device.
    private static void KernelDrivers(Reading reading)
    {
        using var root = Registry64.Machine.OpenSubKey(ServiceCollector.Root) ?? throw new InvalidOperationException(ServiceCollector.Root);
        root.EachSubKeyInParallel(reading, id => "kernel:" + id, (id, key) =>
        {
            if (key.GetValue("Type") is not int type || (type & 0x0B) == 0) return;
            var path = key.Text("ImagePath");
            var file = FileInfo(path ?? $@"System32\drivers\{id}.sys");
            reading.Add("kernel:" + id, Registry64.Readable(key.Text("DisplayName")) ?? id,
                ("kind", "kernel"),
                ("start", ServiceCollector.StartMode(key)),
                ("path", path),
                ("company", file?.CompanyName),
                ("version", file is null ? null : $"{file.FileMajorPart}.{file.FileMinorPart}.{file.FileBuildPart}.{file.FilePrivatePart}"));
        });
    }

    private static FileVersionInfo? FileInfo(string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        path = Environment.ExpandEnvironmentVariables(path.Trim('"'));
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) path = path[12..];
        path = Path.Combine(windows, path);
        // A driver on a network share is not worth waiting for.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        try { return FileVersionInfo.GetVersionInfo(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
