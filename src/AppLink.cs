using Microsoft.Win32;

namespace Performance4Signer;

/// <summary>
/// performance4signer:// lets a website start the app; on macOS it is in packaging/Info.plist.
/// The command has no "%1": nothing from the link ever reaches the app.
/// </summary>
public static class AppLink
{
    private const string Key = @"Software\Classes\performance4signer";

    public static void Set(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!enabled)
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
            return;
        }
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(null, "URL:Performance4 Signer");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, $"\"{Environment.ProcessPath}\"");
    }
}
