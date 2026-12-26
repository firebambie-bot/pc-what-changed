using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Input;
using System.Windows.Markup;
using Microsoft.Win32;
using System.Windows.Threading;
using PcWhatChanged.Core;

namespace PcWhatChanged.App.Window;

internal sealed class Command(Func<Task> run) : ICommand
{
    private bool _enabled = true;

    public bool Enabled
    {
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _enabled;
    public async void Execute(object? parameter) => await run();
}

/// <summary>A snapshot in the lists. The object stays the same when the language changes, so the choice is kept.</summary>
internal sealed class SnapshotChoice(string id) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Id { get; } = id;
    public string Text { get; private set; } = "";

    public void Translate(Texts t)
    {
        Text = SnapshotStore.TimeOf(Id).ToLocalTime().ToString("G", t.Culture);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
    }

    public override string ToString() => Text;
}

internal sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SnapshotStore _store;
    private readonly int _keep;
    private readonly Settings _settings;
    private readonly List<Command> _commands = [];
    private Report? _report;
    private string? _exported;
    private Func<string>? _message;

    public MainViewModel(SnapshotStore store, int keep, Texts t, Settings settings)
    {
        (_store, _keep, T, _settings) = (store, keep, t, settings);
        Search = Add(SearchAsync);
        TakeSnapshot = Add(SnapshotAsync);
        Compare = Add(CompareAsync);
        Export = Add(ExportAsync);
        Open = Add(OpenAsync);
        SwitchLanguage = Add(SwitchLanguageAsync);
        _message = () => T["gui.welcome"];
        RefreshSnapshots();
        RefreshDaily();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Texts T { get; private set; }
    public XmlLanguage Culture => XmlLanguage.GetLanguage(T.Culture.Name);

    public Command Search { get; }
    public Command TakeSnapshot { get; }
    public Command Compare { get; }
    public Command Export { get; }
    public Command Open { get; }
    public Command SwitchLanguage { get; }

    public DateTime Today => DateTime.Today;
    public DateTime? ProblemDate { get; set; } = DateTime.Today;
    public bool DateUnknown { get; set { field = value; Changed(nameof(DateKnown)); } }
    public bool DateKnown => !DateUnknown;

    public ObservableCollection<SnapshotChoice> Snapshots { get; } = [];
    public SnapshotChoice? First { get; set; }
    public SnapshotChoice? Second { get; set; }
    public bool CanCompare => Snapshots.Count >= 2;
    public string SnapshotSummary => Snapshots.Count == 0 ? T["gui.noSnapshot"] : T.Format("gui.snapshots", Snapshots.Count, Snapshots[0].Text);

    private DailyStatus? _daily;
    /// <summary>What Windows really has, never what was last clicked.</summary>
    public bool DailyOn
    {
        get => _daily?.State == DailyState.On;
        // A screen reader changes the value without a click, so the work starts from the value. It waits until the box has finished changing.
        set => Dispatcher.CurrentDispatcher.BeginInvoke(() => SwitchDaily(value));
    }
    public bool Idle => !Busy;
    public string DailyText => _daily?.Describe(T) ?? "";

    public bool Busy { get; private set; }
    public string Message => _message?.Invoke() ?? "";
    public bool HideNames { get; set; }
    public bool HasExport => _exported is not null;
    public ResultView? Result { get; private set; }
    public bool HasResult => Result is not null;

    private Command Add(Func<Task> run)
    {
        var command = new Command(run);
        _commands.Add(command);
        return command;
    }

    private void Changed(string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    private void RefreshSnapshots()
    {
        IReadOnlyList<string> ids;
        try { ids = _store.ListIds(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _message = () => T.Format("error.save", e.Message);
            return;
        }
        var latest = Snapshots.FirstOrDefault()?.Id;
        foreach (var gone in Snapshots.Where(s => !ids.Contains(s.Id)).ToList()) Snapshots.Remove(gone);
        for (var i = 0; i < ids.Count; i++)
            if (i >= Snapshots.Count || Snapshots[i].Id != ids[i]) Snapshots.Insert(i, new SnapshotChoice(ids[i]));
        foreach (var snapshot in Snapshots) snapshot.Translate(T);

        // A new snapshot brings the choice back to the two latest ones.
        if (Snapshots.FirstOrDefault()?.Id == latest && First is not null && Second is not null) return;
        First = Snapshots.ElementAtOrDefault(1);
        Second = Snapshots.ElementAtOrDefault(0);
    }

    private void RefreshDaily()
    {
        try { _daily = DailyTask.Status(); }
        catch (Exception e)
        {
            _daily = null;
            _message = () => T.Format("gui.failed", e.Message);
        }
    }

    private void SwitchDaily(bool on)
    {
        var daily = new DailyTask(_store, _keep, T);
        try
        {
            if (on) daily.TurnOn();
            else daily.TurnOff();
            _message = null;
        }
        catch (Exception e) { _message = () => e is UserException ? e.Message : T.Format("gui.failed", e.Message); }
        RefreshDaily();
        Changed();
    }

    /// <summary>Runs long work away from the window, and turns any failure into a message.</summary>
    private async Task Work(string message, Func<Workflow, Action> run)
    {
        Busy = true;
        _exported = null;
        _message = () => T[message];
        _commands.ForEach(c => c.Enabled = false);
        Changed();
        try
        {
            var workflow = new Workflow(_store, _keep, T);
            var finish = await Task.Run(() => run(workflow));
            _message = null;
            finish();
        }
        catch (UserException e) { _message = () => e.Message; }
        catch (Exception e) { _message = () => T.Format("gui.failed", e.Message); }
        finally
        {
            Busy = false;
            _commands.ForEach(c => c.Enabled = true);
            RefreshSnapshots();
            Changed();
        }
    }

    private void Show(Report report)
    {
        _report = report;
        Result = new ResultView(report, T);
    }

    private Task SearchAsync()
    {
        ProblemStart? problem = null;
        if (!DateUnknown)
        {
            if (ProblemDate is not { } day)
            {
                _message = () => T["gui.dateNeeded"];
                Changed(nameof(Message));
                return Task.CompletedTask;
            }
            problem = new ProblemStart(new DateTimeOffset(day.Date), new DateTimeOffset(day.Date.AddDays(1)));
        }
        return Work("gui.working", w =>
        {
            var report = w.Diagnose(w.TakeSnapshot().Snapshot, problem);
            return () => Show(report);
        });
    }

    private Task SnapshotAsync() => Work("gui.working", w =>
    {
        var (snapshot, _) = w.TakeSnapshot();
        var unread = snapshot.Sources.Where(s => s.Status is SourceStatus.Failed or SourceStatus.TimedOut).Select(s => s.Source).ToList();
        return () => _message = () => T.Format("snapshot.done", T.Date(snapshot.TakenAt), snapshot.DurationMs / 1000.0)
            + (unread.Count > 0 ? " " + T.Format("gui.unread", string.Join(", ", unread.Select(s => T["source." + s]))) : "");
    });

    private Task CompareAsync()
    {
        if (First is null || Second is null || First.Id == Second.Id)
        {
            _message = () => T["gui.sameSnapshot"];
            Changed(nameof(Message));
            return Task.CompletedTask;
        }
        var (first, second) = (First.Id, Second.Id);
        return Work("gui.comparing", w =>
        {
            var report = w.Compare(first, second, null);
            return () => Show(report);
        });
    }

    private Task ExportAsync()
    {
        if (_report is null) return Task.CompletedTask;
        var dialog = new SaveFileDialog
        {
            FileName = $"pc-what-changed-{DateTime.Now:yyyy-MM-dd-HHmmss}.html",
            Filter = $"{T["gui.export.type"]} (*.html)|*.html",
            DefaultExt = ".html",
        };
        if (dialog.ShowDialog() != true) return Task.CompletedTask;
        try
        {
            var report = HideNames ? Redactor.Apply(_report) : _report;
            // The dialog has already asked before replacing a file.
            File.WriteAllText(dialog.FileName, HtmlReport.Write(report, T, HideNames), new UTF8Encoding(false));
            _exported = dialog.FileName;
            _message = () => T.Format("gui.exported", dialog.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _message = () => T.Format("gui.failed", e.Message);
        }
        Changed();
        return Task.CompletedTask;
    }

    private Task OpenAsync()
    {
        try
        {
            if (_exported is not null) Process.Start(new ProcessStartInfo(_exported) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            _message = () => T.Format("gui.failed", e.Message);
            Changed(nameof(Message));
        }
        return Task.CompletedTask;
    }

    private Task SwitchLanguageAsync()
    {
        T = new Texts(T.Language == "fr" ? "en" : "fr");
        _settings.SaveLanguage(T.Language);
        RefreshSnapshots();
        if (_report is not null) Result = new ResultView(_report, T);
        Changed();
        return Task.CompletedTask;
    }
}
