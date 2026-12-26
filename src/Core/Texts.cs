using System.Globalization;

namespace PcWhatChanged.Core;

/// <summary>Every text shown to the user, in French and in English.</summary>
public sealed class Texts(string language)
{
    public string Language { get; } = language;
    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(language == "fr" ? "fr-FR" : "en-US");

    public static Texts For(string? requested) =>
        new((requested ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName).StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en");

    /// <summary>The text for a key, or the key itself so that nothing fails on an unknown code.</summary>
    public string this[string key] => All.TryGetValue(key, out var t) ? (Language == "fr" ? t.Fr : t.En) : key;

    public string Format(string key, params object[] args) => string.Format(Culture, this[key], args);

    public string Date(DateTimeOffset at) => at.ToLocalTime().ToString("g", Culture);

    public string Size(long bytes) => string.Format(Culture, "{0:N1} {1}", bytes / (double)(1L << 30), Language == "fr" ? "Go" : "GB");

    /// <summary>When a change happened, as precisely as it is known.</summary>
    public string Moment(When when)
    {
        if (Date(when.From) == Date(when.To)) return Format("when.at", Date(when.From));
        var (from, to) = (when.From.ToLocalTime(), when.To.ToLocalTime());
        if (from.TimeOfDay == TimeSpan.Zero && to.DateTime == from.DateTime.AddDays(1)) return Format("when.day", from.ToString("d", Culture));
        return Format("when.between", Date(from), Date(to));
    }

    /// <summary>Why a change has its level, in one sentence.</summary>
    public string Reason(RankedChange r) =>
        this["reason." + r.Reason] + (r.Timing == Timing.JustBefore ? this["reason.andJustBefore"] : "") + ".";

    public string Note(Note note) => Format(note.Key, note.Args.Select(a => a is DateTimeOffset date ? Date(date) : a).ToArray());

    public string LevelKey(Level level) => "level." + char.ToLowerInvariant(level.ToString()[0]) + level.ToString()[1..];
    public string LevelName(Level level) => this[LevelKey(level)];

    /// <summary>What happened, in plain words. Windows' history cannot always tell an installation from an update.</summary>
    public string Event(Change c, bool fromHistory) =>
        fromHistory && c is { Kind: ChangeKind.Added, Source: Sources.Programs or Sources.Drivers }
            ? this[$"event.{c.Source}.dated"]
            : this[$"event.{c.Source}.{c.Kind.ToString().ToLowerInvariant()}"];

    public string Unknown(NotComparable u) =>
        $"{this["source." + u.Source]}{(u.Name is null ? "" : $" / {u.Name}")} : {this["unknown." + u.Reason]}.";

    private static readonly string[] DetailFields = ["version", "publisher", "company", "type", "start", "command", "action", "triggers", "path", "adapter"];

    /// <summary>The useful properties of something added or removed.</summary>
    public IEnumerable<(string Name, string Value)> Details(Change c)
    {
        var item = c.After ?? c.Before!;
        foreach (var field in DetailFields)
            if (item.Get(field) is { } value) yield return (this["field." + field], Value(field, value));
    }

    /// <summary>What happened, how many times and when, in one line.</summary>
    public string Sign(Sign s) => $"{this["sign." + s.Kind]}{(s.Detail.Length > 0 ? $" {s.Detail}" : "")} : {SignDates(s)}";

    public string SignDates(Sign s) => $"{Format("report.times", s.Count)}, {(s.Count == 1 ? Format("report.lastOn", Date(s.Last)) : Format("report.between", Date(s.First), Date(s.Last)))}";

    /// <summary>A stored value as a person would read it.</summary>
    public string Value(string field, string? value)
    {
        if (value is null) return this["none"];
        if (field.EndsWith("Bytes", StringComparison.Ordinal) && long.TryParse(value, CultureInfo.InvariantCulture, out var bytes)) return Size(bytes);
        if (field == "triggers") return string.Join(", ", value.Split(", ").Select(v => this["value." + v] is var s && s.StartsWith("value.") ? v : s));
        var text = this["value." + value];
        return text.StartsWith("value.", StringComparison.Ordinal) ? value : text;
    }

    public static IReadOnlyDictionary<string, (string Fr, string En)> All { get; }

    static Texts() => All = Common.Concat(ReportTexts.All).Concat(WindowTexts.All).ToDictionary();

    private static readonly Dictionary<string, (string Fr, string En)> Common = new()
    {
        ["none"] = ("(rien)", "(none)"),
        ["source.programs"] = ("Programmes", "Programs"),
        ["source.storeApps"] = ("Applications du Store", "Store apps"),
        ["source.updates"] = ("Mises à jour Windows", "Windows updates"),
        ["source.drivers"] = ("Pilotes", "Drivers"),
        ["source.services"] = ("Services", "Services"),
        ["source.startup"] = ("Lancé au démarrage", "Startup apps"),
        ["source.tasks"] = ("Tâches planifiées", "Scheduled tasks"),
        ["source.disks"] = ("Espace disque", "Disk space"),
        ["source.network"] = ("Réseau", "Network"),
        ["source.hardware"] = ("Matériel", "Hardware"),

        ["kind.added"] = ("ajouté", "added"),
        ["kind.removed"] = ("supprimé", "removed"),
        ["kind.modified"] = ("modifié", "modified"),

        ["status.ok"] = ("lu", "read"),
        ["status.partial"] = ("lu en partie", "partly read"),
        ["status.failed"] = ("échec", "failed"),
        ["status.timedOut"] = ("trop long, abandonné", "too slow, abandoned"),

        ["field.version"] = ("version", "version"),
        ["field.publisher"] = ("éditeur", "publisher"),
        ["field.company"] = ("éditeur", "publisher"),
        ["field.start"] = ("démarrage", "start mode"),
        ["field.path"] = ("fichier", "file"),
        ["field.account"] = ("compte", "account"),
        ["field.command"] = ("commande", "command"),
        ["field.action"] = ("action", "action"),
        ["field.triggers"] = ("déclencheurs", "triggers"),
        ["field.enabled"] = ("activé", "enabled"),
        ["field.highestRights"] = ("droits élevés", "elevated rights"),
        ["field.freeBytes"] = ("espace libre", "free space"),
        ["field.totalBytes"] = ("capacité", "capacity"),
        ["field.fileSystem"] = ("système de fichiers", "file system"),
        ["field.build"] = ("numéro de build", "build number"),
        ["field.release"] = ("version", "release"),
        ["field.edition"] = ("édition", "edition"),
        ["field.addressing"] = ("adressage IP", "IP addressing"),
        ["field.staticAddresses"] = ("adresses IP fixes", "fixed IP addresses"),
        ["field.staticGateway"] = ("passerelle fixe", "fixed gateway"),
        ["field.manualDns"] = ("DNS choisis à la main", "manually set DNS"),
        ["field.adapter"] = ("carte réseau", "network adapter"),
        ["field.name"] = ("nom", "name"),
        ["field.server"] = ("adresse", "address"),
        ["field.script"] = ("script automatique", "automatic script"),
        ["field.count"] = ("nombre", "count"),
        ["field.type"] = ("type", "type"),
        ["field.kind"] = ("type", "type"),

        ["value.auto"] = ("automatique", "automatic"),
        ["value.autoDelayed"] = ("automatique différé", "automatic, delayed"),
        ["value.manual"] = ("manuel", "manual"),
        ["value.disabled"] = ("désactivé", "disabled"),
        ["value.boot"] = ("au démarrage du PC", "at boot"),
        ["value.system"] = ("au démarrage de Windows", "when Windows starts"),
        ["value.true"] = ("oui", "yes"),
        ["value.false"] = ("non", "no"),
        ["value.dhcp"] = ("automatique", "automatic"),
        ["value.static"] = ("fixe", "fixed"),
        ["value.logon"] = ("à l'ouverture de session", "at sign-in"),
        ["value.idle"] = ("PC inactif", "when idle"),
        ["value.event"] = ("sur un événement", "on an event"),
        ["value.registration"] = ("à sa création", "when created"),
        ["value.session"] = ("changement de session", "on session change"),
        ["value.once"] = ("une fois", "once"),
        ["value.repeated"] = ("répété", "repeated"),
        ["value.daily"] = ("chaque jour", "daily"),
        ["value.weekly"] = ("chaque semaine", "weekly"),
        ["value.monthly"] = ("chaque mois", "monthly"),
        ["value.other"] = ("autre", "other"),
        ["value.device"] = ("pilote de périphérique", "device driver"),
        ["value.kernel"] = ("pilote système", "system driver"),

        ["hidden.routineUpdate"] = ("mise à jour de routine de l'antivirus ou de Windows", "routine antivirus or Windows update"),
        ["hidden.historyOnly"] = ("simple ligne d'historique", "history entry only"),
        ["hidden.duplicate"] = ("déjà listé", "already listed"),
        ["hidden.superseded"] = ("remplacé par une mise à jour plus récente", "replaced by a newer update"),
        ["hidden.sharedComponent"] = ("composant partagé mis à jour par le Store", "shared component updated by the Store"),
        ["hidden.versionInPath"] = ("seul le numéro de version du chemin a changé", "only the version number in the path changed"),
        ["hidden.followsWindows"] = ("suit la mise à jour de Windows", "follows the Windows update"),
        ["hidden.selfManaged"] = ("géré par Windows lui-même", "managed by Windows itself"),
        ["hidden.ownTask"] = ("relevé quotidien de cet outil", "daily snapshot of this tool"),
        ["hidden.smallSpaceChange"] = ("petite variation d'espace libre", "small change in free space"),

        ["unknown.beforeUnreadable"] = ("non lu dans le premier relevé", "not read in the first snapshot"),
        ["unknown.afterUnreadable"] = ("non lu dans le second relevé", "not read in the second snapshot"),
        ["unknown.otherUser"] = ("les deux relevés viennent de deux utilisateurs ; leurs éléments personnels ne sont pas comparés", "the snapshots come from two users; their personal items are not compared"),
        ["unknown.fewerRights"] = ("un des relevés avait moins de droits ; certains éléments ne sont visibles que d'un administrateur", "one snapshot had fewer rights; some items are only visible to an administrator"),
        ["unknown.partlyUnreadable"] = ("illisible dans un des relevés", "unreadable in one of the snapshots"),

        ["snapshot.running"] = ("Relevé en cours...", "Taking a snapshot..."),
        ["snapshot.done"] = ("Relevé {0} enregistré en {1:N1} s.", "Snapshot {0} saved in {1:N1} s."),
        ["snapshot.deleted"] = ("{0} ancien(s) relevé(s) supprimé(s) : seuls les {1} derniers sont gardés.", "{0} old snapshot(s) deleted: only the latest {1} are kept."),
        ["snapshot.items"] = ("{0} éléments", "{0} items"),
        ["snapshot.notElevated"] = ("Pris sans droits administrateur : certaines tâches planifiées peuvent être invisibles.", "Taken without administrator rights: some scheduled tasks may be invisible."),
        ["snapshot.gaps"] = ("{0} élément(s) non lisible(s) : {1}", "{0} unreadable item(s): {1}"),
        ["list.empty"] = ("Aucun relevé. Lancez : pc-what-changed snapshot", "No snapshot yet. Run: pc-what-changed snapshot"),
        ["list.folder"] = ("Dossier : {0}", "Folder: {0}"),
        ["compare.title"] = ("Du {0} au {1}", "From {0} to {1}"),
        ["compare.nothing"] = ("Aucun changement.", "No change."),
        ["compare.count"] = ("{0} changement(s).", "{0} change(s)."),
        ["compare.hidden"] = ("{0} changement(s) de routine masqué(s). Pour les voir : --show-hidden", "{0} routine change(s) hidden. To see them: --show-hidden"),
        ["compare.hiddenTitle"] = ("Masqués", "Hidden"),
        ["compare.unknown"] = ("Impossible à comparer", "Could not be compared"),
        ["compare.machines"] = ("Attention : ces relevés viennent de deux PC différents.", "Warning: these snapshots come from two different PCs."),
        ["compare.needTwo"] = ("Il faut deux relevés pour comparer. Il y en a {0}. La commande « history » montre ce que Windows a gardé en mémoire.", "Two snapshots are needed to compare. There are {0}. The \"history\" command shows what Windows remembers."),
        ["compare.same"] = ("Un seul relevé existe depuis cette date : prenez-en un nouveau, puis comparez.", "There is no newer snapshot to compare with: take a new one, then compare."),
        ["error.unknownSnapshot"] = ("Relevé introuvable : {0}. La commande « list » affiche ceux qui existent.", "Snapshot not found: {0}. The \"list\" command shows the existing ones."),
        ["error.unreadable"] = ("Relevé illisible : {0} ({1})", "Unreadable snapshot: {0} ({1})"),
        ["error.newer"] = ("Le relevé {0} vient d'une version plus récente de l'outil. Mettez l'outil à jour.", "Snapshot {0} comes from a newer version of this tool. Please update the tool."),
        ["error.date"] = ("Date non comprise : {0}. Exemple : 2026-01-31 ou \"2026-01-31 14:30\".", "Date not understood: {0}. Example: 2026-01-31 or \"2026-01-31 14:30\"."),
        ["error.usage"] = ("Commande non comprise : {0}", "Command not understood: {0}"),
        ["error.save"] = ("Impossible d'enregistrer ou de lire les relevés : {0}", "Could not save or read the snapshots: {0}"),
        ["help"] = (
            """
            pc-what-changed : qu'est-ce qui a changé sur mon PC ?
            Lecture seule : cet outil ne modifie, ne désinstalle et ne répare rien.
            Seule exception, si vous la demandez : la tâche planifiée du relevé quotidien.

              (sans commande)             ouvrir la fenêtre
              snapshot                    prendre un relevé
              list                        afficher les relevés
              compare                     comparer les deux derniers relevés
              compare 3 1                 comparer deux relevés, par numéro ou identifiant
              history                     sans relevé antérieur : ce que Windows a gardé en mémoire
              report                      prendre un relevé, puis créer le rapport le plus complet possible
              report 3 1                  rapport HTML entre deux relevés existants
              report --history            rapport HTML à partir de l'historique de Windows
              daily                       dire si le relevé quotidien est activé
              daily on | daily off        activer ou désactiver le relevé quotidien

            Options
              --since 2026-01-31          depuis quand le problème existe (compare, history, report)
              --anonymous                 masquer le nom du PC, l'utilisateur et les adresses IP
              --out FICHIER               nom du rapport HTML
              --show-hidden               afficher aussi les changements de routine
              --json                      résultat de compare ou history au format JSON
              --lang fr|en                langue
              --data-dir DOSSIER          autre dossier pour les relevés
              --keep N                    nombre de relevés gardés (90 par défaut, 2 au minimum)
            """,
            """
            pc-what-changed: what changed on my PC?
            Read-only: this tool does not modify, uninstall or repair anything.
            Only exception, if you ask for it: the scheduled task of the daily snapshot.

              (no command)                open the window
              snapshot                    take a snapshot
              list                        show the snapshots
              compare                     compare the two latest snapshots
              compare 3 1                 compare two snapshots, by number or identifier
              history                     without an earlier snapshot: what Windows remembers
              report                      take a snapshot, then create the fullest report possible
              report 3 1                  HTML report between two existing snapshots
              report --history            HTML report from Windows' own history
              daily                       tell whether the daily snapshot is on
              daily on | daily off        turn the daily snapshot on or off

            Options
              --since 2026-01-31          when the problem started (compare, history, report)
              --anonymous                 hide the PC name, the user and the IP addresses
              --out FILE                  name of the HTML report
              --show-hidden               also show routine changes
              --json                      print the result of compare or history as JSON
              --lang fr|en                language
              --data-dir FOLDER           another folder for the snapshots
              --keep N                    number of snapshots kept (90 by default, at least 2)
            """),
    };
}
