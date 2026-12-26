namespace PcWhatChanged.Core;

/// <summary>Texts of the window.</summary>
internal static class WindowTexts
{
    public static readonly Dictionary<string, (string Fr, string En)> All = new()
    {
        ["gui.title"] = ("Qu'est-ce qui a changé sur ce PC ?", "What changed on this PC?"),
        ["gui.promise"] = ("Lecture seule : l'outil observe, il ne répare rien et n'envoie rien.", "Read-only: the tool observes, it repairs nothing and sends nothing."),
        ["gui.language"] = ("English", "Français"),
        ["gui.language.help"] = ("Afficher l'outil en anglais", "Show the tool in French"),
        ["gui.when"] = ("Le problème a commencé le", "The problem started on"),
        ["gui.unknownDate"] = ("Je ne sais pas", "I don't know"),
        ["gui.search"] = ("Chercher ce qui a changé", "Find what changed"),
        ["gui.search.help"] = ("Prend un relevé, puis le compare à l'état du PC avant le problème.", "Takes a snapshot, then compares it with the state of the PC before the problem."),
        ["gui.more"] = ("Relevés et comparaison à la main", "Snapshots and manual comparison"),
        ["gui.snapshot"] = ("Prendre un relevé", "Take a snapshot"),
        ["gui.snapshot.help"] = ("À faire quand tout va bien : ce relevé servira de point de comparaison.", "Do this while everything works: this snapshot will be the point of comparison."),
        ["gui.from"] = ("Avant", "Before"),
        ["gui.to"] = ("Après", "After"),
        ["gui.compare"] = ("Comparer", "Compare"),
        ["gui.noSnapshot"] = ("Aucun relevé pour l'instant.", "No snapshot yet."),
        ["gui.snapshots"] = ("{0} relevé(s), le dernier du {1}.", "{0} snapshot(s), the latest from {1}."),
        ["gui.working"] = ("Lecture de l'état du PC. Cela prend en général moins de 15 secondes.", "Reading the state of the PC. This usually takes less than 15 seconds."),
        ["gui.comparing"] = ("Comparaison en cours.", "Comparing."),
        ["gui.export"] = ("Enregistrer le rapport", "Save the report"),
        ["gui.export.type"] = ("Rapport HTML", "HTML report"),
        ["gui.hideNames"] = ("Masquer le nom du PC, l'utilisateur et les adresses IP", "Hide the PC name, the user and the IP addresses"),
        ["gui.open"] = ("Ouvrir le rapport", "Open the report"),
        ["gui.exported"] = ("Rapport enregistré : {0}", "Report saved: {0}"),
        ["gui.failed"] = ("Cela n'a pas marché : {0}", "This did not work: {0}"),
        ["gui.unread"] = ("Non lu : {0}.", "Not read: {0}."),
        ["gui.welcome"] = ("Indiquez quand le problème a commencé, puis lancez la recherche.", "Say when the problem started, then start the search."),
        ["gui.dateNeeded"] = ("Choisissez une date, ou cochez « Je ne sais pas ».", "Choose a date, or tick \"I don't know\"."),
        ["gui.sameSnapshot"] = ("Choisissez deux relevés différents.", "Choose two different snapshots."),

        ["daily.choice"] = ("Prendre un relevé chaque jour", "Take a snapshot every day"),
        ["daily.help"] = (
            "Crée une tâche planifiée Windows à votre nom, vers 12 h 30, sans droits administrateur. Décocher la case la supprime.",
            "Creates a Windows scheduled task in your name, around 12:30 PM, without administrator rights. Clearing the box deletes it."),
        ["daily.off"] = ("Relevé quotidien désactivé.", "Daily snapshot is off."),
        ["daily.neverRun"] = ("Relevé quotidien activé. Premier passage à venir.", "Daily snapshot is on. It has not run yet."),
        ["daily.last"] = ("Relevé quotidien activé. Dernier passage le {0}.", "Daily snapshot is on. Last run on {0}."),
        ["daily.lastFailed"] = ("Relevé quotidien activé, mais le passage du {0} a échoué.", "Daily snapshot is on, but the run on {0} failed."),
        ["daily.programMissing"] = ("Le relevé quotidien ne marche plus : le programme a été déplacé ou supprimé. Activez-le de nouveau.", "The daily snapshot no longer works: the program was moved or deleted. Turn it on again."),
        ["daily.disabled"] = ("Le relevé quotidien a été désactivé dans le Planificateur de tâches de Windows.", "The daily snapshot was disabled in Windows Task Scheduler."),
        ["daily.temporaryFolder"] = ("Le programme est ouvert depuis un dossier temporaire. Copiez-le d'abord dans un dossier durable, puis activez le relevé quotidien.", "The program was opened from a temporary folder. Copy it to a lasting folder first, then turn on the daily snapshot."),
        ["daily.refused"] = ("Windows a refusé ce changement : {0}", "Windows refused this change: {0}"),
    };
}
