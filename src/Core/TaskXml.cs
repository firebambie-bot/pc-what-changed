using System.Xml;
using System.Xml.Linq;

namespace PcWhatChanged.Core;

/// <summary>Extracts the useful part of a scheduled task definition.</summary>
public static class TaskXml
{
    public static SortedDictionary<string, string> Read(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var task = XDocument.Load(reader).Root!;
        var ns = task.Name.Namespace;
        var props = new SortedDictionary<string, string>(StringComparer.Ordinal);

        void Set(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) props[name] = value.Trim();
        }

        Set("author", task.Element(ns + "RegistrationInfo")?.Element(ns + "Author")?.Value);
        Set("triggers", string.Join(", ", (task.Element(ns + "Triggers")?.Elements() ?? [])
            .Select(t => TriggerKind(t, ns)).Distinct().Order(StringComparer.Ordinal)));
        Set("action", string.Join(" ; ", (task.Element(ns + "Actions")?.Elements() ?? []).Select(a => Action(a, ns))));

        var principal = task.Element(ns + "Principals")?.Element(ns + "Principal");
        Set("account", principal?.Element(ns + "UserId")?.Value ?? principal?.Element(ns + "GroupId")?.Value);
        if (principal?.Element(ns + "RunLevel")?.Value == "HighestAvailable") props["highestRights"] = "true";
        return props;
    }

    // Kinds only: Windows rewrites the exact dates of many triggers by itself.
    private static string TriggerKind(XElement trigger, XNamespace ns) => trigger.Name.LocalName switch
    {
        "LogonTrigger" => "logon",
        "BootTrigger" => "boot",
        "IdleTrigger" => "idle",
        "EventTrigger" => "event",
        "RegistrationTrigger" => "registration",
        "SessionStateChangeTrigger" => "session",
        "TimeTrigger" => trigger.Element(ns + "Repetition") is null ? "once" : "repeated",
        "CalendarTrigger" when trigger.Element(ns + "ScheduleByDay") is not null => "daily",
        "CalendarTrigger" when trigger.Element(ns + "ScheduleByWeek") is not null => "weekly",
        "CalendarTrigger" => "monthly",
        _ => "other",
    };

    private static string Action(XElement action, XNamespace ns) => action.Name.LocalName switch
    {
        "Exec" => $"{action.Element(ns + "Command")?.Value} {action.Element(ns + "Arguments")?.Value}".Trim(),
        "ComHandler" => "COM " + action.Element(ns + "ClassId")?.Value,
        var other => other,
    };
}
