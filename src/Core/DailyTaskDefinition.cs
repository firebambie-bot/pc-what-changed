using System.Globalization;
using System.Xml.Linq;

namespace PcWhatChanged.Core;

/// <summary>The only thing this tool ever adds to Windows, and only when the user asks for it.</summary>
public static class DailyTaskDefinition
{
    public const string NamePrefix = "pc-what-changed daily snapshot";

    /// <summary>One task per user: two people can share a PC.</summary>
    public static string Name(string user) => $"{NamePrefix} ({string.Concat(user.Split(Path.GetInvalidFileNameChars().Union(['\\', '/']).ToArray()))})";

    /// <summary>Runs as this user, without elevated rights, only while they are signed in: no password is needed or stored.</summary>
    public static string Xml(string program, string arguments, string userSid, DateTime today)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var start = today.Date.AddHours(12).AddMinutes(30).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        // Windows requires this order of elements.
        return new XElement(ns + "Task", new XAttribute("version", "1.2"),
            new XElement(ns + "RegistrationInfo",
                new XElement(ns + "Description", "Takes a read-only snapshot of this PC once a day. Can be turned off in pc-what-changed.")),
            new XElement(ns + "Triggers",
                new XElement(ns + "CalendarTrigger",
                    new XElement(ns + "StartBoundary", start),
                    new XElement(ns + "ScheduleByDay", new XElement(ns + "DaysInterval", 1)))),
            new XElement(ns + "Principals",
                new XElement(ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(ns + "UserId", userSid),
                    new XElement(ns + "LogonType", "InteractiveToken"),
                    new XElement(ns + "RunLevel", "LeastPrivilege"))),
            new XElement(ns + "Settings",
                new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(ns + "DisallowStartIfOnBatteries", false),
                new XElement(ns + "StopIfGoingOnBatteries", false),
                // A PC that was off at noon takes its snapshot later in the day.
                new XElement(ns + "StartWhenAvailable", true),
                new XElement(ns + "ExecutionTimeLimit", "PT5M"),
                new XElement(ns + "Priority", 7)),
            new XElement(ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(ns + "Exec",
                    new XElement(ns + "Command", $"\"{program}\""),
                    new XElement(ns + "Arguments", arguments)))).ToString();
    }
}
