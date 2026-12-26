using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace PcWhatChanged.Core;

/// <summary>
/// Writes a report as one HTML file, without any script or outside resource, so it opens anywhere
/// and can be attached to a ticket.
/// </summary>
public static class HtmlReport
{
    // Accented letters stay readable in the file. Everything that means something in HTML is encoded.
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private const string Css = """
        :root{color-scheme:light dark;--bg:#f5f6f8;--card:#fff;--ink:#1b2130;--soft:#5a6375;--line:#dce0e8;--first:#b3261e;--first-bg:#fdecea;--maybe:#8a5a00;--maybe-bg:#fdf3dc;--low:#4a5568;--low-bg:#e9ecf1;--info-bg:#e8f0fe;--info:#174ea6}
        @media (prefers-color-scheme:dark){:root{--bg:#14171e;--card:#1e222c;--ink:#e8ebf2;--soft:#a3acbd;--line:#333a48;--first:#ff9d94;--first-bg:#46211f;--maybe:#f3c969;--maybe-bg:#3f3214;--low:#b6bfce;--low-bg:#2c3240;--info-bg:#1d2b45;--info:#a8c7fa}}
        *{box-sizing:border-box}
        body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.5 "Segoe UI",system-ui,sans-serif}
        main{max-width:860px;margin:0 auto;padding:32px 20px 48px}
        h1{font-size:28px;line-height:1.2;margin:0 0 12px}
        h2{font-size:20px;margin:0}
        h3{font-size:17px;margin:0;overflow-wrap:anywhere}
        p{margin:0}
        .facts{display:flex;flex-wrap:wrap;gap:4px 28px;margin:0;color:var(--soft)}
        .facts div{display:flex;gap:6px}
        .facts dd{margin:0;color:var(--ink)}
        .tally{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin:24px 0 16px}
        .tally a{display:block;padding:12px 16px;border-radius:8px;text-decoration:none;color:var(--c);background:var(--b)}
        .tally strong{display:block;font-size:30px;line-height:1.1}
        .first{--c:var(--first);--b:var(--first-bg)}.maybe{--c:var(--maybe);--b:var(--maybe-bg)}.low{--c:var(--low);--b:var(--low-bg)}
        .box{padding:14px 16px;border-radius:8px;background:var(--info-bg);margin:20px 0}
        .box h2{font-size:17px;color:var(--info);margin-bottom:4px}
        ul.plain{margin:8px 0 0;padding-left:20px}
        section,details.group{margin-top:32px}
        section>p.help,details.group>p.help{color:var(--soft);margin:2px 0 12px}
        summary{cursor:pointer}
        summary h2{display:inline}
        .change{background:var(--card);border:1px solid var(--line);border-radius:8px;padding:14px 16px;margin-top:10px;break-inside:avoid}
        .change .what{color:var(--soft);font-size:14px}
        .tag{display:inline-block;font-weight:600;color:var(--c)}
        .why{margin-top:8px}
        table{border-collapse:collapse;margin-top:10px;font-size:14px;width:100%;table-layout:fixed}
        th,td{text-align:left;vertical-align:top;padding:4px 12px 4px 0;overflow-wrap:anywhere;font-weight:400}
        th{color:var(--soft);width:150px}
        thead th{font-size:13px}
        td.new{font-weight:600}
        .signs td:first-child{width:40%}
        footer{margin-top:40px;padding-top:16px;border-top:1px solid var(--line);color:var(--soft);font-size:14px}
        footer p+p{margin-top:6px}
        @media (max-width:560px){.tally{gap:8px}.tally a{padding:10px;font-size:14px}th{width:96px}}
        @media print{body{background:#fff}main{max-width:none;padding:0}}
        """;

    public static string Write(Report r, Texts t, bool anonymous, bool showHidden = false)
    {
        var h = new StringBuilder();
        // Names come from the PC and could contain anything: every one of them goes through E.
        static string E(string text) => Encoder.Encode(text);
        void Line(string html) => h.Append(html).Append('\n');

        Line($"""
            <!DOCTYPE html>
            <html lang="{t.Language}">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{E(t["report.title"])}</title>
            <style>{Css}</style>
            </head>
            <body><main>
            <h1>{E(t["report.title"])}</h1>
            <dl class="facts">
            """);
        void Fact(string name, string value) => Line($"<div><dt>{E(name)}</dt><dd>{E(value)}</dd></div>");
        Fact(t["report.period"], t.Format("report.fromTo", t.Date(r.From), t.Date(r.To)));
        if (r.Problem is { } problem) Fact(t["report.problem"], problem.From == problem.To ? t.Date(problem.From) : problem.From.ToLocalTime().ToString("d", t.Culture));
        Fact(t["report.pc"], string.Join(" → ", r.Machines.Select(m => m.Name).Distinct()));
        Fact(t["report.user"], string.Join(" → ", r.Machines.Select(m => m.User).Distinct()));
        Fact(t["report.windows"], string.Join(" → ", r.Machines.Select(m => m.OsBuild).Distinct()));
        Line("</dl>");

        if (r.DifferentMachines) Line($"<div class=\"box\"><h2>{E(t["compare.machines"])}</h2></div>");
        if (r.FromHistory) Line($"<div class=\"box\"><h2>{E(t["report.historyTitle"])}</h2><p>{E(t["report.historyBody"])}</p></div>");

        (Level Level, string Class)[] levels = [(Level.CheckFirst, "first"), (Level.Possible, "maybe"), (Level.Unlikely, "low")];
        Line("<nav class=\"tally\">");
        foreach (var (level, css) in levels)
            Line($"<a class=\"{css}\" href=\"#{css}\"><strong>{r.Changes.Count(c => c.Level == level)}</strong>{E(t.LevelName(level))}</a>");
        Line("</nav>");
        Line($"<p>{E(t[r.Changes.Count == 0 ? "report.nothing" : "report.intro"])}</p>");

        if (r.Signs.Any(s => s.Serious))
        {
            Line($"<div class=\"box\"><h2>{E(t["report.seriousSigns"])}</h2><ul class=\"plain\">");
            foreach (var s in r.Signs.Where(s => s.Serious)) Line($"<li>{E(t.Sign(s))}</li>");
            Line($"</ul><p>{E(t["report.seriousSignsHelp"])}</p></div>");
        }

        foreach (var (level, css) in levels)
        {
            var group = r.Changes.Where(c => c.Level == level).ToList();
            var folded = level == Level.Unlikely;
            var title = $"<h2 class=\"tag\">{E(t.LevelName(level))} ({group.Count})</h2>";
            Line(folded ? $"<details class=\"group {css}\" id=\"{css}\"><summary>{title}</summary>" : $"<section class=\"{css}\" id=\"{css}\">{title}");
            Line($"<p class=\"help\">{E(t[group.Count == 0 ? "report.noneHere" : t.LevelKey(level) + ".help"])}</p>");
            foreach (var change in group) WriteChange(change);
            Line(folded ? "</details>" : "</section>");
        }

        if (r.Signs.Count > 0)
        {
            Line($"<section><h2>{E(t["report.signs"])}</h2><p class=\"help\">{E(t["report.signsHelp"])}</p><div class=\"change\"><table class=\"signs\"><tbody>");
            foreach (var s in r.Signs)
                Line($"<tr><td>{E(t["sign." + s.Kind])}</td><td>{E(s.Detail)}</td><td>{E(t.SignDates(s))}</td></tr>");
            Line("</tbody></table></div></section>");
        }

        if (r.Missing.Count + r.NotComparable.Count > 0)
        {
            Line($"<section><h2>{E(t["report.missing"])}</h2><ul class=\"plain\">");
            foreach (var note in r.Missing) Line($"<li>{E(t.Note(note))}</li>");
            foreach (var u in r.NotComparable) Line($"<li>{E(t.Unknown(u))}</li>");
            Line("</ul></section>");
        }

        if (r.Hidden.Count > 0)
        {
            Line($"<details class=\"group\"{(showHidden ? " open" : "")}><summary><h2>{E(t["report.hidden"])} ({r.Hidden.Count})</h2></summary><ul class=\"plain\">");
            foreach (var x in r.Hidden) Line($"<li>{E(t.Event(x.Change, r.FromHistory))} : {E(x.Change.Name)} ({E(t["hidden." + x.Reason])})</li>");
            Line("</ul></details>");
        }

        Line($"<footer><p>{E(t.Format("report.footer", r.ToolVersion))}</p><p>{E(t[anonymous ? "report.anonymous" : "report.private"])}</p></footer>");
        Line("</main></body></html>");
        return h.ToString();

        void WriteChange(RankedChange ranked)
        {
            var change = ranked.Change;
            Line($"<article class=\"change\"><h3>{E(change.Name)}</h3><p class=\"what\">{E(t.Event(change, ranked.FromHistory))}, {E(t.Moment(ranked.When))}</p>");
            Line($"<p class=\"why\"><span class=\"tag\">{E(t["report.why"])}</span> {E(t.Reason(ranked))}</p>");
            if (change.Kind == ChangeKind.Modified)
            {
                Line($"<table><thead><tr><th></th><th>{E(t["report.before"])}</th><th>{E(t["report.after"])}</th></tr></thead><tbody>");
                foreach (var f in change.Fields)
                    Line($"<tr><th>{E(t["field." + f.Field])}</th><td>{E(t.Value(f.Field, f.Before))}</td><td class=\"new\">{E(t.Value(f.Field, f.After))}</td></tr>");
                Line("</tbody></table>");
            }
            else if (t.Details(change).ToList() is { Count: > 0 } details)
            {
                Line("<table><tbody>");
                foreach (var (name, value) in details) Line($"<tr><th>{E(name)}</th><td>{E(value)}</td></tr>");
                Line("</tbody></table>");
            }
            Line("</article>");
        }
    }
}
