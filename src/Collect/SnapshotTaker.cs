using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

/// <summary>What a collector fills in. Reading only: no collector ever writes to the PC.</summary>
public sealed class Reading
{
    public List<Item> Items { get; } = [];
    public List<Gap> Gaps { get; } = [];
    public bool LimitedByRights { get; set; }

    public void Add(string key, string name, params (string Prop, string? Value)[] props)
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (prop, value) in props)
            if (!string.IsNullOrWhiteSpace(value)) values[prop] = value.Trim();
        lock (Items) Items.Add(new Item(key, name.Trim(), values));
    }

    /// <summary>Runs one part of a collector. If it fails, only the items under this key prefix are unknown.</summary>
    public void Part(string keyPrefix, Action read)
    {
        try { read(); }
        catch (Exception e) { lock (Gaps) Gaps.Add(new Gap(keyPrefix, SnapshotTaker.Describe(e))); }
    }
}

public static class SnapshotTaker
{
    /// <summary>A source that takes longer is abandoned, so that a snapshot stays under 30 seconds.</summary>
    public static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(25);

    private static readonly (string Source, Action<Reading> Read)[] Collectors =
    [
        (Sources.Programs, ProgramCollectors.Programs),
        (Sources.StoreApps, ProgramCollectors.StoreApps),
        (Sources.Updates, UpdateCollector.Read),
        (Sources.Drivers, DriverCollector.Read),
        (Sources.Services, ServiceCollector.Read),
        (Sources.Startup, StartupCollector.Read),
        (Sources.Tasks, TaskCollector.Read),
        (Sources.Disks, MachineCollectors.Disks),
        (Sources.Network, MachineCollectors.Network),
        (Sources.Hardware, MachineCollectors.Hardware),
    ];

    public static string ToolVersion =>
        typeof(SnapshotTaker).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    /// <summary>The daily task can run right after the PC starts, when everything is slow, and nobody waits for it.</summary>
    public static readonly TimeSpan UnattendedTimeout = TimeSpan.FromMinutes(2);

    public static Snapshot Take(Func<DateTimeOffset, string> newId, TimeSpan? sourceTimeout = null)
    {
        var at = DateTimeOffset.Now;
        var clock = Stopwatch.StartNew();
        var machine = Machine();
        var runs = Collectors.Select(c => (c.Source, Task: Start(c.Source, c.Read))).ToList();
        var results = new List<SourceResult>();
        foreach (var (source, task) in runs)
        {
            var left = (sourceTimeout ?? SourceTimeout) - clock.Elapsed;
            results.Add(task.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero)
                ? task.Result
                : new SourceResult { Source = source, Status = SourceStatus.TimedOut, DurationMs = clock.ElapsedMilliseconds });
        }
        return new Snapshot
        {
            Id = newId(at),
            TakenAt = at,
            ToolVersion = ToolVersion,
            DurationMs = clock.ElapsedMilliseconds,
            Machine = machine,
            Sources = results,
        };
    }

    // A dedicated background thread: a source that hangs cannot keep the program alive.
    private static Task<SourceResult> Start(string source, Action<Reading> read)
    {
        var done = new TaskCompletionSource<SourceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() => done.SetResult(Run(source, read))) { IsBackground = true, Name = source }.Start();
        return done.Task;
    }

    private static SourceResult Run(string source, Action<Reading> read)
    {
        var clock = Stopwatch.StartNew();
        var reading = new Reading();
        try
        {
            read(reading);
            return new SourceResult
            {
                Source = source,
                Status = reading.Gaps.Count == 0 ? SourceStatus.Ok : SourceStatus.Partial,
                DurationMs = clock.ElapsedMilliseconds,
                LimitedByRights = reading.LimitedByRights,
                Gaps = reading.Gaps,
                Items = reading.Items.Select(WithoutSecrets).OrderBy(i => i.Key, StringComparer.Ordinal).ToList(),
            };
        }
        catch (Exception e)
        {
            return new SourceResult { Source = source, Status = SourceStatus.Failed, DurationMs = clock.ElapsedMilliseconds, Error = Describe(e) };
        }
    }

    // The single point every value goes through before it can reach the disk.
    private static Item WithoutSecrets(Item item) => item with
    {
        Name = SecretMasker.Apply(item.Name),
        Props = new SortedDictionary<string, string>(item.Props.ToDictionary(p => p.Key, p => SecretMasker.Apply(p.Value)), StringComparer.Ordinal),
    };

    internal static string Describe(Exception e)
    {
        if (e is TargetInvocationException { InnerException: { } inner }) e = inner;
        return SecretMasker.Apply($"{e.GetType().Name} 0x{e.HResult:X8}: {e.Message.ReplaceLineEndings(" ").Trim()}");
    }

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static MachineInfo Machine() => new()
    {
        Name = Environment.MachineName,
        User = $@"{Environment.UserDomainName}\{Environment.UserName}",
        Elevated = IsElevated(),
        OsBuild = Registry64.WindowsBuild(),
    };
}

internal static partial class Registry64
{
    private const string CurrentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public static RegistryKey Machine => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
    public static RegistryKey Machine32 => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
    public static RegistryKey User => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);

    public static string WindowsBuild()
    {
        using var key = Machine.OpenSubKey(CurrentVersion);
        return $"{key?.GetValue("CurrentBuildNumber") ?? "0"}.{key?.GetValue("UBR") ?? 0}";
    }

    public static RegistryKey? WindowsVersion() => Machine.OpenSubKey(CurrentVersion);

    /// <summary>A value as text, without expanding variables such as %SystemRoot%.</summary>
    public static string? Text(this RegistryKey key, string? name) => key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
    {
        null => null,
        string s => s,
        string[] many => string.Join(", ", many.Where(s => s.Length > 0)),
        int n => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>Visits each subkey. One that cannot be opened becomes a gap instead of stopping the source.</summary>
    public static void EachSubKey(this RegistryKey key, Reading reading, Func<string, string> gapKey, Action<string, RegistryKey> visit)
    {
        foreach (var name in key.GetSubKeyNames())
        {
            reading.Part(gapKey(name), () =>
            {
                using var sub = key.OpenSubKey(name);
                if (sub is not null) visit(name, sub);
            });
        }
    }

    /// <summary>For keys that lead to one file each: right after the PC starts, reading hundreds of files one by one is slow.</summary>
    public static void EachSubKeyInParallel(this RegistryKey key, Reading reading, Func<string, string> gapKey, Action<string, RegistryKey> visit) =>
        Parallel.ForEach(key.GetSubKeyNames(), new ParallelOptions { MaxDegreeOfParallelism = 8 }, name => reading.Part(gapKey(name), () =>
        {
            using var sub = key.OpenSubKey(name);
            if (sub is not null) visit(name, sub);
        }));

    [LibraryImport("shlwapi.dll", EntryPoint = "SHLoadIndirectString", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int LoadIndirectString(string source, [Out] char[] buffer, int size, IntPtr reserved);

    /// <summary>Resolves names stored as "@file.dll,-123" or "@oem1.inf,%name%;Readable name".</summary>
    public static string? Readable(string? text)
    {
        if (string.IsNullOrEmpty(text) || text[0] != '@') return text;
        var semicolon = text.LastIndexOf(';');
        if (semicolon > 0) return text[(semicolon + 1)..];
        var buffer = new char[1024];
        return LoadIndirectString(text, buffer, buffer.Length, IntPtr.Zero) == 0
            ? new string(buffer, 0, Math.Max(0, Array.IndexOf(buffer, '\0')))
            : null;
    }
}
