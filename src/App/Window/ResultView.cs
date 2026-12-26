using PcWhatChanged.Core;

namespace PcWhatChanged.App.Window;

internal sealed record Row(string Label, string Before, string After)
{
    public bool HasBefore => Before.Length > 0;
}

internal sealed record ChangeView(string Name, string What, string Reason, IReadOnlyList<Row> Rows);

internal sealed record LevelView(Level Level, string Name, string Help, IReadOnlyList<ChangeView> Changes)
{
    public int Count => Changes.Count;
    public string Title => $"{Name} ({Count})";
    /// <summary>The last level starts folded, to keep the eye on the first ones.</summary>
    public bool Open { get; set; } = Level != Level.Unlikely && Changes.Count > 0;
}

/// <summary>A report ready to display in one language.</summary>
internal sealed class ResultView
{
    public ResultView(Report r, Texts t)
    {
        Period = t.Format("compare.title", t.Date(r.From), t.Date(r.To));
        Intro = t[r.Changes.Count == 0 ? "report.nothing" : "report.intro"];
        Notice = r.DifferentMachines ? t["compare.machines"] : r.FromHistory ? $"{t["report.historyTitle"]}. {t["report.historyBody"]}" : "";
        Why = t["report.why"];
        Levels = Enum.GetValues<Level>().Select(level =>
        {
            var changes = r.Changes.Where(c => c.Level == level).Select(c => View(c, t)).ToList();
            return new LevelView(level, t.LevelName(level), t[changes.Count == 0 ? "report.noneHere" : t.LevelKey(level) + ".help"], changes);
        }).ToList();
        SignsTitle = t["report.signs"];
        SignsHelp = t["report.signsHelp"];
        Signs = r.Signs.Select(t.Sign).ToList();
        SeriousTitle = t["report.seriousSigns"];
        Serious = r.Signs.Where(s => s.Serious).Select(t.Sign).ToList();
        SeriousHelp = t["report.seriousSignsHelp"];
        MissingTitle = t["report.missing"];
        Missing = r.Missing.Select(t.Note).Concat(r.NotComparable.Select(t.Unknown)).ToList();
        HiddenTitle = $"{t["report.hidden"]} ({r.Hidden.Count})";
        Hidden = r.Hidden.Select(h => $"{t.Event(h.Change, r.FromHistory)} : {h.Change.Name} ({t["hidden." + h.Reason]})").ToList();
    }

    public string Period { get; }
    public string Intro { get; }
    public string Notice { get; }
    public bool HasNotice => Notice.Length > 0;
    public string Why { get; }
    public IReadOnlyList<LevelView> Levels { get; }
    public string SignsTitle { get; }
    public string SignsHelp { get; }
    public IReadOnlyList<string> Signs { get; }
    public string SeriousTitle { get; }
    public IReadOnlyList<string> Serious { get; }
    public string SeriousHelp { get; }
    public bool HasSerious => Serious.Count > 0;
    public bool HasSigns => Signs.Count > 0;
    public bool HasMissing => Missing.Count > 0;
    public bool HasHidden => Hidden.Count > 0;
    public string MissingTitle { get; }
    public IReadOnlyList<string> Missing { get; }
    public string HiddenTitle { get; }
    public IReadOnlyList<string> Hidden { get; }

    private static ChangeView View(RankedChange r, Texts t) => new(
        r.Change.Name,
        $"{t.Event(r.Change, r.FromHistory)}, {t.Moment(r.When)}",
        t.Reason(r),
        r.Change.Kind == ChangeKind.Modified
            ? r.Change.Fields.Select(f => new Row(t["field." + f.Field], t.Value(f.Field, f.Before), t.Value(f.Field, f.After))).ToList()
            : t.Details(r.Change).Select(d => new Row(d.Name, "", d.Value)).ToList());
}
