using Microsoft.Win32;
using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

internal static class ProgramCollectors
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    // Never Win32_Product: it is slow and can start repairs.
    public static void Programs(Reading reading)
    {
        FromHive(reading, "machine64:", Registry64.Machine);
        FromHive(reading, "machine32:", Registry64.Machine32);
        FromHive(reading, Comparer.UserScope, Registry64.User);
    }

    private static void FromHive(Reading reading, string scope, RegistryKey hive) => reading.Part(scope, () =>
    {
        using var root = hive.OpenSubKey(Uninstall);
        root?.EachSubKey(reading, id => scope + id, (id, key) =>
        {
            var name = key.Text("DisplayName");
            // The same entries that the Windows settings page leaves out.
            if (string.IsNullOrWhiteSpace(name) || key.Text("SystemComponent") == "1" || key.Text("ParentKeyName") is not null) return;
            reading.Add(scope + id, name,
                ("version", key.Text("DisplayVersion")),
                ("publisher", key.Text("Publisher")),
                ("installDate", key.Text("InstallDate")));
        });
    });

    /// <summary>Package folders are named Name_Version_Architecture_Resource_PublisherId.</summary>
    public static void StoreApps(Reading reading)
    {
        using var root = Registry64.User.OpenSubKey(Packages);
        if (root is null) return;
        var apps = root.GetSubKeyNames()
            .Select(n => n.Split('_'))
            .Where(p => p.Length == 5 && (p[3].Length == 0 || p[3] == "neutral"))
            .GroupBy(p => $"{Comparer.UserScope}{p[0]}_{p[4]}_{p[2]}", StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
            reading.Add(app.Key, app.First()[0], ("version", string.Join(", ", app.Select(p => p[1]).Distinct().Order(StringComparer.Ordinal))));
    }
}
