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
}
