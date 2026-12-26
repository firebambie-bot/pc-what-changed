using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;
using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

/// <summary>Reads the few events that tell about changes or about trouble. Nothing is written to the logs.</summary>
public static class HistoryReader
{
    // Provider and event numbers wanted in each log.
    private static readonly (string Log, (string Provider, int[] Ids)[] Wanted)[] Logs =
    [
        ("System",
        [
            ("Service Control Manager", [7040, 7045]),
            ("Microsoft-Windows-WindowsUpdateClient", [20]),
            ("Microsoft-Windows-WER-SystemErrorReporting", [1001]),
            ("Microsoft-Windows-Kernel-Power", [41]),
            ("Microsoft-Windows-WHEA-Logger", [18]),
            ("disk", [7]),
        ]),
        ("Application",
        [
            ("MsiInstaller", [1033, 1034]),
            ("Application Error", [1000]),
            ("Application Hang", [1002]),
        ]),
        ("Microsoft-Windows-Kernel-PnP/Configuration", [("Microsoft-Windows-Kernel-PnP", [400])]),
    ];

    private const int MaximumPerLog = 5000;

    public static (IReadOnlyList<LogEvent> Events, IReadOnlyList<LogCoverage> Logs) Read(DateTimeOffset from)
    {
        var results = Logs.AsParallel().AsOrdered().Select(l => ReadLog(l.Log, l.Wanted, from)).ToList();
        return (results.SelectMany(r => r.Events).ToList(), results.Select(r => r.Coverage).ToList());
    }

    private static (List<LogEvent> Events, LogCoverage Coverage) ReadLog(string log, (string Provider, int[] Ids)[] wanted, DateTimeOffset from)
    {
        var events = new List<LogEvent>();
        try
        {
            var since = from.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            var sources = string.Join(" or ", wanted.Select(w => $"(Provider[@Name='{w.Provider}'] and ({string.Join(" or ", w.Ids.Select(i => $"EventID={i}"))}))"));
            // Newest first, so that the limit drops the oldest ones.
            using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, $"*[System[TimeCreated[@SystemTime>='{since}'] and ({sources})]]") { ReverseDirection = true }))
            {
                while (events.Count < MaximumPerLog && reader.ReadEvent() is { } record)
                    using (record)
                        if (Convert(record) is { } e) events.Add(e);
            }
            if (events.Count == MaximumPerLog) return (events, new LogCoverage(log, events[^1].Time, null));

            using var oldest = new EventLogReader(new EventLogQuery(log, PathType.LogName));
            using var first = oldest.ReadEvent();
            return (events, new LogCoverage(log, first?.TimeCreated is { } time ? new DateTimeOffset(time) : null, null));
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException)
        {
            return (events, new LogCoverage(log, null, SnapshotTaker.Describe(e)));
        }
    }

    private static LogEvent? Convert(EventRecord record)
    {
        if (record.TimeCreated is not { } time) return null;
        var data = new Dictionary<string, string>();
        var root = XElement.Parse(record.ToXml());
        var values = root.Elements().FirstOrDefault(e => e.Name.LocalName is "EventData")?.Elements().Where(e => e.Name.LocalName == "Data") ?? [];
        foreach (var (value, position) in values.Select((v, i) => (v, i)))
        {
            var text = SecretMasker.Apply(value.Value.Trim());
            data[position.ToString(CultureInfo.InvariantCulture)] = text;
            if (value.Attribute("Name")?.Value is { } name) data[name] = text;
        }
        return new LogEvent(record.ProviderName, record.Id, new DateTimeOffset(time), data);
    }
}
