namespace PcWhatChanged.Core;

/// <summary>Texts of the window.</summary>
internal static class WindowTexts
{
    public static readonly Dictionary<string, (string Fr, string En)> All = new()
    {
        ["gui.title"] = ("Qu'est-ce qui a changé sur ce PC ?", "What changed on this PC?"),
        ["gui.promise"] = ("Lecture seule : rien n'est modifié sur ce PC, rien n'est envoyé.", "Read-only: nothing is modified on this PC, nothing is sent."),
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
    };
}
