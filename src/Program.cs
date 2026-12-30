using Avalonia;
using Avalonia.Controls;
using Velopack;

namespace Performance4Signer;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // First: the installer and the updater start the app with their own arguments and it must end right away.
        var velopack = VelopackApp.Build()
            // Otherwise a second click on the icon installs a waiting update and kills the app while it signs.
            .SetAutoApplyOnStartup(false)
            .OnRestarted(_ => Updates.JustRestarted = true);
        if (OperatingSystem.IsWindows())
        {
            velopack.OnAfterInstallFastCallback(_ => AppLink.Set(true));
            velopack.OnBeforeUninstallFastCallback(_ =>
            {
                Autostart.Set(false);
                AppLink.Set(false);
                // The settings stay; installing again turns the start after sign-in on again.
                try { Settings.Load(Settings.DefaultPath).Update(s => s.StartAtLoginDecided = false); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            });
        }
        velopack.Run();

        using var single = new Mutex(true, "Performance4Signer", out var first);
        if (first) BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        // The default on macOS is Helvetica, whose lines cut the accents off capitals.
        .WithInterFont()
        .With(new MacOSPlatformOptions { ShowInDock = false });
}
