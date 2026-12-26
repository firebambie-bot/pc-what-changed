using PcWhatChanged.Core;

namespace PcWhatChanged.Collect;

internal static class TaskCollector
{
    public static void Read(Reading reading)
    {
        // Windows does not tell a standard user that some tasks are hidden from them.
        reading.LimitedByRights = !SnapshotTaker.IsElevated();
        dynamic service = Com.Create("Schedule.Service");
        service.Connect();
        Folder(reading, service.GetFolder(@"\"));
    }

    private static void Folder(Reading reading, dynamic folder)
    {
        string path = folder.Path;
        var prefix = path.EndsWith('\\') ? path : path + '\\';
        reading.Part(prefix, () =>
        {
            const int includeHidden = 1;
            foreach (dynamic task in folder.GetTasks(includeHidden))
            {
                string key = task.Path;
                string name = task.Name;
                reading.Part(key, () =>
                {
                    bool enabled = task.Enabled;
                    string xml = task.Xml;
                    var props = TaskXml.Read(xml);
                    props["enabled"] = enabled ? "true" : "false";
                    reading.Items.Add(new Item(key, name, props));
                });
            }
            foreach (dynamic child in folder.GetFolders(0)) Folder(reading, child);
        });
    }
}
