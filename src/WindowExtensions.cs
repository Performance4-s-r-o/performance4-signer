using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Performance4Signer;

/// <summary>
/// A full-screen browser has a desktop of its own on macOS. Without this the window opens on
/// another one and the system takes the user away from the browser. Avalonia has no setting for it.
/// </summary>
internal static partial class WindowExtensions
{
    private const nuint CanJoinAllSpaces = 1 << 0;
    private const nuint FullScreenAuxiliary = 1 << 8;

    public static void ShowOverFullScreenApps(this Window window)
    {
        Apply(window);
        window.Show();
        // Again, in case showing the window changed it.
        Apply(window);
    }

    private static void Apply(Window window)
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (window.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSWindow: not 0 } handle) return;
        Send(handle.NSWindow, Selector("setCollectionBehavior:"), CanJoinAllSpaces | FullScreenAuxiliary);
    }

    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Selector(string name);

    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static partial void Send(nint receiver, nint selector, nuint value);
}
