using System.Globalization;
using Microsoft.Win32;
using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

internal static class MachineCollectors
{
    public static void Disks(Reading reading)
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            var letter = drive.Name.TrimEnd('\\');
            reading.Part(letter, () =>
            {
                if (!drive.IsReady) throw new IOException("not ready");
                reading.Add(letter, drive.VolumeLabel.Length > 0 ? $"{letter} ({drive.VolumeLabel})" : letter,
                    ("fileSystem", drive.DriveFormat),
                    ("totalBytes", drive.TotalSize.ToString(CultureInfo.InvariantCulture)),
                    ("freeBytes", drive.TotalFreeSpace.ToString(CultureInfo.InvariantCulture)));
            });
        }
    }

    public static void Network(Reading reading)
    {
        reading.Part("adapter:", () =>
        {
            using var interfaces = Registry64.Machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces");
            foreach (var row in Wmi.Query("SELECT GUID, NetConnectionID, Name, ConfigManagerErrorCode FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL"))
            {
                var id = Wmi.Text(row, "GUID");
                if (string.IsNullOrEmpty(id)) continue;
                const string disabledByUser = "22";
                using var ip = interfaces?.OpenSubKey(id);
                var isStatic = ip?.GetValue("EnableDHCP") is 0;
                reading.Add("adapter:" + id, Wmi.Text(row, "NetConnectionID")!,
                    ("adapter", Wmi.Text(row, "Name")),
                    ("enabled", Wmi.Text(row, "ConfigManagerErrorCode") == disabledByUser ? "false" : "true"),
                    ("addressing", ip is null ? null : isStatic ? "static" : "dhcp"),
                    // Addresses given by the router change by themselves, so they are kept apart from the chosen ones.
                    ("addresses", isStatic ? null : ip?.Text("DhcpIPAddress")),
                    ("automaticDns", ip?.Text("DhcpNameServer")),
                    ("staticAddresses", isStatic ? ip?.Text("IPAddress") : null),
                    ("staticGateway", isStatic ? ip?.Text("DefaultGateway") : null),
                    ("manualDns", ip?.Text("NameServer")));
            }
        });
        reading.Part(Comparer.UserScope + "proxy", () =>
        {
            using var key = Registry64.User.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            var enabled = key?.GetValue("ProxyEnable") is 1;
            reading.Add(Comparer.UserScope + "proxy", "Proxy",
                ("enabled", enabled ? "true" : "false"),
                ("server", enabled ? key?.Text("ProxyServer") : null),
                ("script", key?.Text("AutoConfigURL")));
        });
    }

    // No serial number is read.
    public static void Hardware(Reading reading)
    {
        reading.Part("cpu", () =>
        {
            foreach (var (row, n) in Wmi.Query("SELECT Name FROM Win32_Processor").Select((r, n) => (r, n)))
                reading.Add($"cpu:{n}", "Processor", ("name", Wmi.Text(row, "Name")));
        });
        reading.Part("memory", () =>
        {
            var modules = Wmi.Query("SELECT Capacity FROM Win32_PhysicalMemory");
            var total = modules.Sum(m => Convert.ToInt64(m["Capacity"], CultureInfo.InvariantCulture));
            reading.Add("memory", "RAM", ("totalBytes", total.ToString(CultureInfo.InvariantCulture)), ("count", modules.Count.ToString(CultureInfo.InvariantCulture)));
        });
        reading.Part("bios", () =>
        {
            using var key = Registry64.Machine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            reading.Add("bios", "BIOS / UEFI", ("publisher", key?.Text("BIOSVendor")), ("version", key?.Text("BIOSVersion")));
            reading.Add("board", "Motherboard", ("publisher", key?.Text("BaseBoardManufacturer")), ("name", key?.Text("BaseBoardProduct")));
        });
        reading.Part("gpu:", () => Counted(reading, "gpu:", "SELECT Name FROM Win32_VideoController", "Name"));
        // USB sticks come and go: only internal drives are listed.
        reading.Part("disk:", () => Counted(reading, "disk:", "SELECT Model FROM Win32_DiskDrive WHERE InterfaceType <> 'USB'", "Model"));
    }

    private static void Counted(Reading reading, string prefix, string query, string property)
    {
        foreach (var group in Wmi.Query(query).Select(r => Wmi.Text(r, property)).OfType<string>().GroupBy(n => n))
            reading.Add(prefix + group.Key, group.Key, ("count", group.Count().ToString(CultureInfo.InvariantCulture)));
    }
}
