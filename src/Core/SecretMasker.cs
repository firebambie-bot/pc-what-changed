using System.Text.RegularExpressions;

namespace PcWhatChanged.Core;

/// <summary>
/// Hides values that look like secrets in command lines and addresses, before anything is written to disk.
/// It prefers hiding too much to hiding too little, but it cannot recognise every secret.
/// </summary>
public static partial class SecretMasker
{
    public const string Mask = "***";

    private const string SecretWord =
        @"(?:pass(?:word|wd|phrase)?|pwd|pw|secret|token|bearer|credentials?|cred|api[-_]?key|access[-_]?key|account[-_]?key|private[-_]?key|license[-_]?key|product[-_]?key|serial|auth(?:orization)?|sig(?:nature)?|sas|encodedcommand|enc|cookie|session(?:id)?|key)";

    // A quoted value, or everything up to the next blank or separator.
    private const string Value = @"(?:""[^""]*""?|'[^']*'?|[^\s;&""',]+)";

    // name=value or name:value, also in URLs and connection strings.
    [GeneratedRegex(@"(?<name>(?<![A-Za-z0-9])[A-Za-z0-9_.-]*" + SecretWord + @"[""']?\s*[=:]\s*)(?:(?:Bearer|Basic|Token)\s+)?(?<value>" + Value + ")", RegexOptions.IgnoreCase)]
    private static partial Regex Assigned();

    // --name value, -name value, /name value. The next option is not a value.
    [GeneratedRegex(@"(?<name>(?<=^|\s)(?:--?|/)[A-Za-z0-9_.-]*" + SecretWord + @"\s+)(?!-)(?<value>" + Value + ")", RegexOptions.IgnoreCase)]
    private static partial Regex Spaced();

    // -p value and -pValue. A lone number is most likely a port.
    [GeneratedRegex(@"(?<name>(?<=\s)-p\s+)(?!-|\d{1,5}(?:\s|$))(?<value>" + Value + ")")]
    private static partial Regex ShortPassword();

    // -u user:password
    [GeneratedRegex(@"(?<name>(?<=\s)(?:-u|--user)[\s=]+[^\s:""']+:)(?<value>[^\s""']+)")]
    private static partial Regex UserAndPassword();

    // scheme://user:password@host
    [GeneratedRegex(@"(?<name>[a-z][a-z0-9+.-]*://)(?<value>[^\s/@]+)(?=@)", RegexOptions.IgnoreCase)]
    private static partial Regex UrlCredentials();

    // Tokens with a well-known shape.
    [GeneratedRegex(@"(?<name>)(?<value>\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_\w{20,}|glpat-[\w-]{16,}|sk-[\w-]{16,}|xox[abprs]-[\w-]{10,}|A(?:KIA|SIA)[A-Z0-9]{16}|AIza[\w-]{30,}|eyJ[\w-]{8,}\.[\w-]+(?:\.[\w-]*)?))")]
    private static partial Regex KnownTokens();

    // Windows product keys.
    [GeneratedRegex(@"(?<name>)(?<value>\b(?:[A-Z0-9]{5}-){4}[A-Z0-9]{5}\b)")]
    private static partial Regex ProductKey();

    // Long unbroken runs mixing letters and digits.
    [GeneratedRegex(@"(?<name>)(?<value>(?<![\w+=-])(?=[\w+-]*\d)(?=[\w+-]*[A-Za-z])[A-Za-z0-9_+-]{32,}={0,2})")]
    private static partial Regex LongRandom();

    [GeneratedRegex(@"^\{?[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\}?$", RegexOptions.IgnoreCase)]
    private static partial Regex GuidOnly();

    [GeneratedRegex(@"\d{4,}|[0-9a-f]{16,}|(?:\d+[A-Za-z]+){4,}", RegexOptions.IgnoreCase)]
    private static partial Regex LooksRandom();

    public static string Apply(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (var regex in (Regex[])[UrlCredentials(), Assigned(), Spaced(), UserAndPassword(), ShortPassword(), KnownTokens(), ProductKey()])
            text = regex.Replace(text, m => m.Groups["name"].Value + Mask);
        return LongRandom().Replace(text, m =>
            GuidOnly().IsMatch(m.Value) || !LooksRandom().IsMatch(m.Value) ? m.Value : Mask);
    }
}
