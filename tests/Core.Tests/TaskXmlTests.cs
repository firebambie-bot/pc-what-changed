using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public class TaskXmlTests
{
    [Fact]
    public void Useful_parts_are_read_and_dates_are_not()
    {
        var props = TaskXml.Read("""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Author>Ana</Author></RegistrationInfo>
              <Triggers>
                <LogonTrigger />
                <CalendarTrigger><StartBoundary>2026-01-01T03:00:00</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>
              </Triggers>
              <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Actions><Exec><Command>C:\a.exe</Command><Arguments>/quiet</Arguments></Exec></Actions>
            </Task>
            """);
        Assert.Equal(@"C:\a.exe /quiet", props["action"]);
        Assert.Equal("daily, logon", props["triggers"]);
        Assert.Equal("S-1-5-18", props["account"]);
        Assert.Equal("true", props["highestRights"]);
        Assert.DoesNotContain(props.Values, v => v.Contains("2026"));
    }

    [Fact]
    public void The_daily_task_runs_without_elevated_rights_or_password()
    {
        var xml = DailyTaskDefinition.Xml(@"C:\Tools & co\pc-what-changed.exe", "snapshot --data-dir \"C:\\x\"", "S-1-5-21-1-2-3-1001", new DateTime(2026, 1, 10));
        var props = TaskXml.Read(xml);
        Assert.Equal("daily", props["triggers"]);
        Assert.StartsWith("\"C:\\Tools & co\\pc-what-changed.exe\" snapshot", props["action"]);
        Assert.DoesNotContain("highestRights", props.Keys);
        Assert.Contains("InteractiveToken", xml);
        Assert.Contains("LeastPrivilege", xml);
    }

    [Fact]
    public void The_daily_task_of_this_tool_is_not_presented_as_a_change()
    {
        var name = DailyTaskDefinition.Name("ana");
        var r = Make.Compare(Sources.Tasks, [], [Make.Item(@"\" + name, name)]);
        Assert.Empty(r.Changes);
        Assert.Equal("ownTask", Assert.Single(r.Hidden).Reason);
        Assert.Contains("hidden.ownTask", Texts.All.Keys);
    }
}
