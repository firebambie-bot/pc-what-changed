using System.Runtime.InteropServices;
using PcWhatChanged.App.Window;
using PcWhatChanged.Core;

namespace PcWhatChanged.App;

/// <summary>One program, two faces: the window without a command, the command line with one.</summary>
internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        CommandLine.Options options;
        try { options = CommandLine.Parse(args, Texts.For(null)); }
        catch (UserException) { return CommandLine.Main(args); }
        if (options.Quiet)
        {
            HideOwnConsole();
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
        }
        if (options.Words.Count > 0) return CommandLine.Main(args);

        HideOwnConsole();
        var settings = new Settings(Path.Combine(Path.GetDirectoryName(options.Directory)!, "settings.json"));
        var t = Texts.For(options.Language ?? settings.Language);
        return new MainWindowHost().Run(new SnapshotStore(options.Directory), options.Keep, t, settings);
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetConsoleProcessList([Out] uint[] processes, uint count);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();

    // Older Windows opens a console for this program. If nobody else uses it, it was opened for nothing.
    private static void HideOwnConsole()
    {
        if (GetConsoleProcessList(new uint[2], 2) == 1) FreeConsole();
    }
}
