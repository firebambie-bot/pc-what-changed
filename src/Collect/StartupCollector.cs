using Microsoft.Win32;
using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

internal static class StartupCollector
{
    private const string CurrentVersion = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";
    private const string Approved = CurrentVersion + @"Explorer\StartupApproved\";
    private const string StoreTasks = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    private const string Machine = "machine:";

    public static void Read(Reading reading)
    {
        RunKeys(reading, Machine, "64", Registry64.Machine, Registry64.Machine, "Run");
        RunKeys(reading, Machine, "32", Registry64.Machine32, Registry64.Machine, "Run32");
        RunKeys(reading, Comparer.UserScope, "", Registry64.User, Registry64.User, "Run");
        Folder(reading, Machine, Environment.SpecialFolder.CommonStartup, Registry64.Machine);
        Folder(reading, Comparer.UserScope, Environment.SpecialFolder.Startup, Registry64.User);
        reading.Part(Comparer.UserScope + "store:", () => StoreApps(reading));
        reading.Part(Machine + "winlogon:", () => Winlogon(reading));
    }

    private static void RunKeys(Reading reading, string scope, string view, RegistryKey hive, RegistryKey approvedHive, string approvedName)
    {
        foreach (var kind in (string[])["Run", "RunOnce"])
        {
            var prefix = $"{scope}{kind}{view}:";
            reading.Part(prefix, () =>
            {
                using var key = hive.OpenSubKey(CurrentVersion + kind);
                if (key is null) return;
                using var approved = approvedHive.OpenSubKey(Approved + approvedName);
                foreach (var name in key.GetValueNames())
                {
                    if (key.Text(name) is not { Length: > 0 } command) continue;
                    reading.Add(prefix + name, name.Length == 0 ? "(default)" : name,
                        ("command", command), ("enabled", kind == "Run" ? Enabled(approved, name) : "true"));
                }
            });
        }
    }

    private static void Folder(Reading reading, string scope, Environment.SpecialFolder folder, RegistryKey approvedHive)
    {
        var prefix = scope + "folder:";
        reading.Part(prefix, () =>
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length == 0 || !Directory.Exists(path)) return;
            using var approved = approvedHive.OpenSubKey(Approved + "StartupFolder");
            foreach (var file in Directory.EnumerateFiles(path))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                reading.Add(prefix + name, Path.GetFileNameWithoutExtension(name),
                    ("command", Target(file)), ("enabled", Enabled(approved, name)));
            }
        });
    }

    // Task Manager stores its choice in the first byte: odd means disabled.
    private static string Enabled(RegistryKey? approved, string name) =>
        approved?.GetValue(name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1 ? "false" : "true";

    private static string? Target(string file)
    {
        if (!file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return file;
        try
        {
            // Opens the shortcut to read it. It is never saved.
            dynamic shortcut = Com.Create("WScript.Shell").CreateShortcut(file);
            return $"{(string)shortcut.TargetPath} {(string)shortcut.Arguments}".Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void StoreApps(Reading reading)
    {
        using var root = Registry64.User.OpenSubKey(StoreTasks);
        if (root is null) return;
        foreach (var family in root.GetSubKeyNames())
        {
            using var app = root.OpenSubKey(family);
            foreach (var task in app?.GetSubKeyNames() ?? [])
            {
                using var key = app!.OpenSubKey(task);
                // Only startup tasks have both values. 2 and 4 mean enabled, by the user or by policy.
                if (key?.GetValue("State") is not int state || key.GetValue("UserEnabledStartupOnce") is null) continue;
                reading.Add($"{Comparer.UserScope}store:{family}:{task}", $"{family.Split('_')[0]} ({task})",
                    ("enabled", state is 2 or 4 ? "true" : "false"));
            }
        }
    }

    private static void Winlogon(Reading reading)
    {
        using var key = Registry64.Machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
        foreach (var name in (string[])["Shell", "Userinit"])
            if (key?.Text(name) is { } command) reading.Add($"{Machine}winlogon:{name}", $"Winlogon {name}", ("command", command));
    }
}
