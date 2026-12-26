using System.Text.Json;

namespace PcWhatChanged.App;

/// <summary>The few choices kept between two uses, next to the snapshots.</summary>
internal sealed class Settings
{
    private sealed record Content(string? Language);

    private readonly string _path;

    public Settings(string path)
    {
        _path = path;
        try { Language = File.Exists(path) ? JsonSerializer.Deserialize<Content>(File.ReadAllText(path))?.Language : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }

    public string? Language { get; private set; }

    public void SaveLanguage(string language)
    {
        Language = language;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(new Content(language)));
        }
        // Losing this choice is not worth an error message.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
