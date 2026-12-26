using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;
using PcWhatChanged.Core;

namespace PcWhatChanged.App;

internal enum DailyState { Off, On, ProgramMissing, DisabledInWindows }

/// <param name="LastRun">Null when it has never run.</param>
/// <param name="LastFailed">The last run did not end well.</param>
internal sealed record DailyStatus(DailyState State, DateTimeOffset? LastRun, bool LastFailed)
{
    public string Describe(Texts t) => State switch
    {
        DailyState.Off => t["daily.off"],
        DailyState.ProgramMissing => t["daily.programMissing"],
        DailyState.DisabledInWindows => t["daily.disabled"],
        _ when LastRun is null => t["daily.neverRun"],
        _ => t.Format(LastFailed ? "daily.lastFailed" : "daily.last", t.Date(LastRun.Value)),
    };
}

/// <summary>Turns the daily snapshot on and off. This is the only class that changes anything in Windows.</summary>
internal sealed partial class DailyTask(SnapshotStore store, int keep, Texts t)
{
    private const int NotFound = unchecked((int)0x80070002);

    private static string Name => DailyTaskDefinition.Name(Environment.UserName);

    private static dynamic Folder()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        service.Connect();
        return service.GetFolder(@"\");
    }

    private static dynamic? Find(dynamic folder)
    {
        try { return folder.GetTask(Name); }
        catch (Exception e) when (e.HResult == NotFound) { return null; }
    }

    public static DailyStatus Status()
    {
        dynamic? task = Find(Folder());
        if (task is null) return new(DailyState.Off, null, false);

        var program = XDocument.Parse((string)task.Xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value.Trim('"');
        var state = !(bool)task.Enabled ? DailyState.DisabledInWindows : File.Exists(program) ? DailyState.On : DailyState.ProgramMissing;
        const int neverRun = 0x41303, running = 0x41301;
        int result = task.LastTaskResult;
        DateTime last = task.LastRunTime;
        return new(state, result == neverRun || last.Year < 2000 ? null : new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Local)), result is not (0 or running));
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetLongPathNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetLongPathName(string path, [Out] char[] result, uint size);

    /// <summary>The same folder can also be written in a short form, such as C:\Users\RUNNER~1.</summary>
    private static string LongPath(string path)
    {
        var result = new char[32768];
        var length = GetLongPathName(path, result, (uint)result.Length);
        return length > 0 && length < result.Length ? new string(result, 0, (int)length) : path;
    }

    public void TurnOn()
    {
        var program = Environment.ProcessPath!;
        // Opened straight from a zip file, the program is in a folder that Windows will empty.
        if (LongPath(program).StartsWith(LongPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            throw new UserException(t["daily.temporaryFolder"]);

        var arguments = "snapshot --quiet";
        if (store.Directory != SnapshotStore.DefaultDirectory) arguments += $" --data-dir \"{store.Directory}\"";
        if (keep != SnapshotStore.DefaultKeep) arguments += string.Create(CultureInfo.InvariantCulture, $" --keep {keep}");
        using var user = WindowsIdentity.GetCurrent();
        var xml = DailyTaskDefinition.Xml(program, arguments, user.User!.Value, DateTime.Today);

        const int createOrUpdate = 6, interactiveToken = 3;
        try { Folder().RegisterTask(Name, xml, createOrUpdate, null, null, interactiveToken, null); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { throw new UserException(t.Format("daily.refused", e.Message.Trim())); }
    }

    public void TurnOff()
    {
        var folder = Folder();
        if (Find(folder) is null) return;
        try { folder.DeleteTask(Name, 0); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { throw new UserException(t.Format("daily.refused", e.Message.Trim())); }
    }
}
