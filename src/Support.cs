using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace Performance4Signer;

public static class Support
{
    /// <summary>Counts only: certificate names are personal data.</summary>
    public static string Details(IEnumerable<CertificateState> certificates)
    {
        var states = certificates.CountBy(s => s).Select(s => $"{s.Key}: {s.Value}");
        var error = Certificates.LastError is { } code ? $"\nError: 0x{code:X8}" : "";
        return $"Performance4 Signer {AppInfo.Version}\n{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}\n{string.Join('\n', states)}{error}";
    }

    /// <summary>The button tells how it went.</summary>
    public static async Task CopyAsync(Button button, IEnumerable<CertificateState> certificates)
    {
        try
        {
            await TopLevel.GetTopLevel(button)!.Clipboard!.SetTextAsync(Details(certificates));
            button.Content = Texts.Get("Copied");
        }
        // Another program holds the clipboard; a failed copy must not end the app.
        catch (Exception) { button.Content = Texts.Get("CopyFailed"); }
    }
}
