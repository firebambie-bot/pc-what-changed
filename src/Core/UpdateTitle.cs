using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

/// <summary>Reads the title of an update, which Windows translates.</summary>
public static partial class UpdateTitle
{
    // French titles really say "2267602 Ko" or "Ko4052623": the translation took KB for kilobytes.
    [GeneratedRegex(@"\bK[BO]\s?(?<n>\d{6,8})\b|\b(?<n>\d{6,8})\s?K[BO]\b", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    // The Store writes its own number, then the package name.
    [GeneratedRegex(@"^9[A-Z0-9]{11}-(?<package>.+)$")]
    private static partial Regex Store();

    public static string? Kb(string title) => Number().Match(title) is { Success: true } m ? "KB" + m.Groups["n"].Value : null;

    public static string? StorePackage(string title) => Store().Match(title) is { Success: true } m ? m.Groups["package"].Value : null;
}
