using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using PcWhatChanged.Core;

namespace PcWhatChanged.App.Window;

/// <summary>Starts the window with the colours of Windows, light or dark.</summary>
internal sealed class MainWindowHost
{
    public int Run(SnapshotStore store, int keep, Texts t, Settings settings)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var dark = IsDark();
        // With high contrast, Windows' own colours must win.
        app.ThemeMode = SystemParameters.HighContrast ? ThemeMode.System : dark ? ThemeMode.Dark : ThemeMode.Light;
        foreach (var (name, light, night) in Palette)
            app.Resources[name] = SystemParameters.HighContrast
                ? name.EndsWith("Back", StringComparison.Ordinal) ? SystemColors.WindowBrush : SystemColors.WindowTextBrush
                : Brush(dark ? night : light);
        return app.Run(new MainWindow { DataContext = new MainViewModel(store, keep, t, settings) });
    }

    // Same colours as the HTML report.
    private static readonly (string Name, string Light, string Dark)[] Palette =
    [
        ("PageBack", "#F5F6F8", "#14171E"), ("CardBack", "#FFFFFF", "#1E222C"), ("LineBrush", "#DCE0E8", "#333A48"),
        ("Ink", "#1B2130", "#E8EBF2"), ("SoftInk", "#5A6375", "#A3ACBD"),
        ("CheckFirstInk", "#B3261E", "#FF9D94"), ("CheckFirstBack", "#FDECEA", "#46211F"),
        ("PossibleInk", "#8A5A00", "#F3C969"), ("PossibleBack", "#FDF3DC", "#3F3214"),
        ("UnlikelyInk", "#4A5568", "#B6BFCE"), ("UnlikelyBack", "#E9ECF1", "#2C3240"),
        ("InfoInk", "#174EA6", "#A8C7FA"), ("InfoBack", "#E8F0FE", "#1D2B45"),
    ];

    private static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static bool IsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }
}
