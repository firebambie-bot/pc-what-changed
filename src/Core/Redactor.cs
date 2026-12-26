using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

/// <summary>Hides the PC name, the user names and the IP addresses in a report that will be shared.</summary>
public sealed partial class Redactor
{
    public const string Pc = "[PC]", User = "[user]", Ip = "[IP]";

    [GeneratedRegex(@"(?<=[\\/]Users[\\/])(?!Public\b|Default\b|All Users\b)[^\\/""]+", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileFolder();

    [GeneratedRegex(@"S-1-(?:5-21|12-1)(?:-\d+)+|[\w.+-]+@[\w-]+\.[\w.-]+", RegexOptions.IgnoreCase)]
    private static partial Regex SidOrEmail();

    [GeneratedRegex(@"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])|(?<![\w:])(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}(?![\w:])", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    // Fields where four numbers with points are a version, not an address.
    private static readonly HashSet<string> VersionFields = ["version", "build", "release", "date", "installDate"];

    private readonly List<(Regex Regex, string Mask)> _names = [];

    private Redactor(IEnumerable<MachineInfo> machines)
    {
        foreach (var m in machines)
        {
            var parts = m.User.Split('\\');
            Hide(parts[^1], User);
            Hide(m.Name, Pc);
            // The domain of a company also says where the PC comes from.
            if (parts.Length > 1) Hide(parts[0], Pc);
        }
    }

    private void Hide(string name, string mask)
    {
        if (name.Length > 0) _names.Add((new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), mask));
    }

    public static Report Apply(Report report)
    {
        var r = new Redactor(report.Machines);
        return report with
        {
            Machines = report.Machines.Select(m => m with { Name = Pc, User = User }).ToList(),
            Changes = report.Changes.Select(c => c with { Change = r.Change(c.Change) }).ToList(),
            Hidden = report.Hidden.Select(h => h with { Change = r.Change(h.Change) }).ToList(),
            NotComparable = report.NotComparable.Select(n => n with { Name = n.Name is null ? null : r.Names(n.Name) }).ToList(),
            Missing = report.Missing.Select(n => new Note(n.Key, n.Args.Select(a => a is string s ? r.Text(s) : a).ToList())).ToList(),
            Signs = report.Signs.Select(s => s with { Detail = r.Names(s.Detail) }).ToList(),
        };
    }

    private Change Change(Change c) => c with
    {
        Name = Names(c.Name),
        Before = Item(c.Before),
        After = Item(c.After),
        Fields = c.Fields.Select(f => new FieldChange(f.Field, Field(f.Field, f.Before), Field(f.Field, f.After))).ToList(),
    };

    private Item? Item(Item? item) => item is null ? null : new Item(Names(item.Key), Names(item.Name),
        new SortedDictionary<string, string>(item.Props.ToDictionary(p => p.Key, p => Field(p.Key, p.Value)!), StringComparer.Ordinal));

    private string? Field(string field, string? value) => value is null ? null : VersionFields.Contains(field) ? value : Text(value);

    private string Text(string text) => Address().Replace(Names(text), Ip);

    private string Names(string text)
    {
        text = SidOrEmail().Replace(ProfileFolder().Replace(text, User), User);
        foreach (var (regex, mask) in _names) text = regex.Replace(text, mask);
        return text;
    }
}
