using Velopack;
using Velopack.Sources;

namespace Performance4Signer;

/// <summary>Installs new versions by itself, only while nothing is being signed.</summary>
public static class Updates
{
    // Plain files of the newest release: the GitHub API allows 60 requests an hour for a whole company behind one address.
    private const string Feed = "https://github.com/Performance4-s-r-o/performance4-signer/releases/latest/download";
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    /// <summary>The updater has just started the app, after a failed update too: do not try again at once, or it never stops.</summary>
    public static bool JustRestarted { get; set; }

    /// <summary>Not started from the source code, copied by hand or opened straight from the disk image.</summary>
    public static bool IsInstalled => new UpdateManager(new SimpleWebSource(Feed)).IsInstalled
        && (!OperatingSystem.IsMacOS() || Environment.ProcessPath!.Contains("/Applications/"));

    public static async Task RunAsync(Func<bool> isBusy, Action quit)
    {
        if (!IsInstalled) return;
        if (JustRestarted) await Task.Delay(Interval);
        while (true)
        {
            try
            {
                var manager = new UpdateManager(new SimpleWebSource(Feed));
                if (await manager.CheckForUpdatesAsync() is { } update)
                {
                    await manager.DownloadUpdatesAsync(update);
                    while (isBusy()) await Task.Delay(TimeSpan.FromSeconds(30));
                    manager.WaitExitThenApplyUpdates(update, silent: true, restart: true);
                    quit();
                    return;
                }
            }
            // Offline, a proxy or a full disk: signing works without updates, the next round tries again.
            catch (Exception) { }
            await Task.Delay(Interval);
        }
    }
}
