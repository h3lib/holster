using Avalonia;

namespace Holster.Ui;

static class Program
{
    /// <summary>Venture's folder can be given with --venture, to work on a copy.</summary>
    public static string VentureRoot { get; private set; } = Venture.DefaultRoot;

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--venture", var root]) VentureRoot = Path.GetFullPath(root);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
