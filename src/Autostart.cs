using System.Security;
using Microsoft.Win32;

namespace Performance4Signer;

/// <summary>Start after sign-in, for the current user only.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "cz.performance4.signer";

    private static string LaunchAgent => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", Name + ".plist");

    private static string Command => $"\"{Environment.ProcessPath}\"";

    private static string Plist => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
          <key>Label</key><string>{Name}</string>
          <key>ProgramArguments</key><array><string>{SecurityElement.Escape(Environment.ProcessPath)}</string></array>
          <key>RunAtLoad</key><true/>
        </dict></plist>
        """;

    public static bool IsEnabled
    {
        get
        {
            try
            {
                // An entry left behind by a moved or older copy of the app starts nothing.
                if (!OperatingSystem.IsWindows()) return File.Exists(LaunchAgent) && File.ReadAllText(LaunchAgent) == Plist;
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) as string == Command;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return false; }
        }
    }

    public static void Set(bool enabled)
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
        else if (!enabled) File.Delete(LaunchAgent);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LaunchAgent)!);
            File.WriteAllText(LaunchAgent, Plist);
        }
    }
}
