using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

internal static partial class UpdateCollector
{
    [GeneratedRegex(@"\bKB\d{6,8}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Kb();

    public static void Read(Reading reading)
    {
        using (var key = Registry64.WindowsVersion())
        {
            reading.Add("windows", "Windows",
                ("edition", key?.Text("EditionID")),
                ("release", key?.Text("DisplayVersion")),
                ("build", Registry64.WindowsBuild()));
        }

        // What Windows lists as installed. Incomplete on its own, hence the history below.
        reading.Part("cbs:", () =>
        {
            foreach (var row in Wmi.Query("SELECT HotFixID, Description FROM Win32_QuickFixEngineering"))
            {
                var id = Wmi.Text(row, "HotFixID");
                if (id is null || !Kb().IsMatch(id) || reading.Items.Any(i => i.Key == "cbs:" + id)) continue;
                reading.Add("cbs:" + id, id, ("kb", id), ("type", Wmi.Text(row, "Description")));
            }
        });

        // The local history of Windows Update. This call does not contact any server.
        reading.Part("history:", () => History(reading));
    }

    private static void History(Reading reading)
    {
        dynamic session = Com.Create("Microsoft.Update.Session");
        session.ClientApplicationID = "pc-what-changed";
        dynamic searcher = session.CreateUpdateSearcher();
        int total = searcher.GetTotalHistoryCount();
        if (total == 0) return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Newest first: the first line about an update gives its current state.
        foreach (dynamic entry in searcher.QueryHistory(0, Math.Min(total, 1000)))
        {
            const int installation = 1, succeeded = 2, succeededWithErrors = 3;
            int result = entry.ResultCode;
            if (result is not (succeeded or succeededWithErrors)) continue;
            string title = entry.Title ?? "";
            if (title.Length == 0) continue;
            var kb = Kb().Match(title) is { Success: true } m ? m.Value.ToUpperInvariant() : null;
            var key = "history:" + (kb ?? (string)entry.UpdateIdentity.UpdateID);
            if (!seen.Add(key) || (int)entry.Operation != installation) continue;
            var date = DateTime.SpecifyKind((DateTime)entry.Date, DateTimeKind.Utc);
            reading.Add(key, title, ("kb", kb), ("date", date.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        }
    }
}

internal static class Com
{
    public static dynamic Create(string progId) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(progId, throwOnError: true)!)!;
}

internal static class Wmi
{
    public static List<ManagementBaseObject> Query(string query)
    {
        using var searcher = new ManagementObjectSearcher(query);
        using var results = searcher.Get();
        return results.Cast<ManagementBaseObject>().ToList();
    }

    public static string? Text(ManagementBaseObject row, string property) =>
        Convert.ToString(row[property], CultureInfo.InvariantCulture)?.Trim();
}
