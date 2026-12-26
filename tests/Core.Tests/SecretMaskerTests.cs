using PcWhatChanged.Core;

namespace PcWhatChanged.Core.Tests;

public class SecretMaskerTests
{
    // Invented values, assembled so that no scanner takes them for real ones.
    [Theory]
    [InlineData("app.exe --password=hunter2", "hunter2")]
    [InlineData("app.exe --password hunter2", "hunter2")]
    [InlineData("app.exe /pwd:hunter2 /quiet", "hunter2")]
    [InlineData("app.exe -Password \"two words\"", "two words")]
    [InlineData("app.exe -p hunter2", "hunter2")]
    [InlineData("app.exe --db-password hunter2 --x", "hunter2")]
    [InlineData("app.exe MY_API_KEY=abc123", "abc123")]
    [InlineData("curl -u bob:hunter2 https://x", "hunter2")]
    [InlineData("curl -H \"Authorization: Bearer abc.def\"", "abc.def")]
    [InlineData("https://bob:hunter2@example.com/x", "hunter2")]
    [InlineData("https://example.com/x?token=abc123&b=1", "abc123")]
    [InlineData("Server=x;User Id=y;Password=hunter2;", "hunter2")]
    [InlineData("powershell -EncodedCommand SQBFAFgA", "SQBFAFgA")]
    [InlineData("agent.exe a1b2c3d4e5f6a7b8c9d0a1b2c3d4e5f6a7b8", "a1b2c3d4e5f6")]
    [InlineData("setup.exe ABCDE-12345-FGHIJ-67890-KLMNO", "12345")]
    public void Secrets_are_masked(string text, string secret)
    {
        var masked = SecretMasker.Apply(text);
        Assert.DoesNotContain(secret, masked);
        Assert.Contains(SecretMasker.Mask, masked);
    }

    [Fact]
    public void Known_token_shapes_are_masked() =>
        Assert.Equal("run ***", SecretMasker.Apply("run gh" + "p_" + new string('a', 36)));

    [Theory]
    [InlineData(@"""C:\Program Files\Some App\app.exe"" --minimized --port 8080 -p 8080")]
    [InlineData(@"C:\Windows\System32\svchost.exe -k netsvcs -p -s Schedule")]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.21.3231.0_x64__8wekyb3d8bbwe\wt.exe")]
    [InlineData("{8A69D345-D564-463C-AFF1-A69D9E530F96}")]
    [InlineData("MsiExec.exe /X{8A69D345-D564-463C-AFF1-A69D9E530F96}")]
    [InlineData("10.0.26100.1 KB5030211 2026-01-31")]
    [InlineData(@"%SystemRoot%\system32\compattelrunner.exe -maintenance")]
    [InlineData("Microsoft Windows Desktop Runtime - 8.0.11 (x64)")]
    [InlineData("KeePass Password Safe 2.57")]
    public void Ordinary_text_is_left_alone(string text) => Assert.Equal(text, SecretMasker.Apply(text));
}
