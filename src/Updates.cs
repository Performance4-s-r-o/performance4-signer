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

    public static async Task RunAsync(Func<bool> isBusy, Action quit)
    {
        if (JustRestarted) await Task.Delay(Interval);
        while (true)
        {
            try
            {
                var manager = new UpdateManager(new SimpleWebSource(Feed));
                // Started from the source code or copied by hand.
                if (!manager.IsInstalled) return;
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
