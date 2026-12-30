using Avalonia;
using Avalonia.Controls;

namespace Performance4Signer;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var single = new Mutex(true, "Performance4Signer", out var first);
        if (first) BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        // The default on macOS is Helvetica, whose lines cut the accents off capitals.
        .WithInterFont()
        .With(new MacOSPlatformOptions { ShowInDock = false });
}
