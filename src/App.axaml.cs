using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Performance4Signer;

public sealed class App : Application
{
    private readonly Settings _settings = Settings.Load(Settings.DefaultPath);
    private readonly TrayIcon _tray = new();
    private readonly NativeMenuItem _statusItem = new() { IsEnabled = false };
    private readonly NativeMenuItem _settingsItem = new();
    private readonly NativeMenuItem _quitItem = new();
    private LocalServer? _server;
    private SettingsWindow? _settingsWindow;
    private string _status = "Starting";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override async void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        // Not in the designer or in tests.
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;

        Texts.Use(_settings.Language);
        // macOS paints a one-color icon white or black to suit the menu bar; Windows has colored ones.
        var icon = OperatingSystem.IsMacOS() ? "tray-mac" : "icon";
        _tray.Icon = new WindowIcon(AssetLoader.Open(new Uri($"avares://Performance4Signer/Assets/{icon}.png")));
        MacOSProperties.SetIsTemplateIcon(_tray, true);
        _tray.ToolTipText = "Performance4 Signer";
        CreateMenu();
        UpdateMenu();
        TrayIcon.SetIcons(this, [_tray]);

        _server = new LocalServer(
            (request, cancelled) => Dispatcher.UIThread.InvokeAsync(() => ConfirmAsync(request, cancelled)),
            _settings.IsBlocked);
        desktop.Exit += (_, _) => _server.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        try
        {
            await _server.StartAsync();
            _status = "Running";
        }
        // Windows refuses a reserved port with a bare SocketException.
        catch (Exception e) when (e is IOException or SocketException)
        {
            _status = "PortTaken";
        }
        UpdateMenu();
        // Websites find the app only while it runs. Not from the disk image or the source code: that place does not last.
        var firstStart = Updates.IsInstalled && !_settings.StartAtLoginDecided;
        if (firstStart)
        {
            try
            {
                // Saved first: with settings that cannot be read or saved, it must not turn on again what the user turned off.
                _settings.Update(s => s.StartAtLoginDecided = true);
                Autostart.Set(true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        // A tray icon alone does not tell a new user that the app runs and what to set.
        if (firstStart || !File.Exists(Settings.DefaultPath)) ShowSettings();
        await Updates.RunAsync(() => _server.IsBusy || _settingsWindow is not null, () => desktop.Shutdown());
    }

    private string StatusText => Texts.Get(_status, LocalServer.DefaultPort.ToString());

    // macOS cannot replace the menu of a tray icon, so the items stay and only their texts change.
    private void CreateMenu()
    {
        _settingsItem.Click += (_, _) => ShowSettings();
        _quitItem.Click += (_, _) => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        _tray.Menu = new NativeMenu { _statusItem, new NativeMenuItemSeparator(), _settingsItem, _quitItem };
    }

    private void UpdateMenu()
    {
        _statusItem.Header = StatusText;
        _settingsItem.Header = Texts.Get("Settings");
        _quitItem.Header = Texts.Get("Quit");
    }

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings, StatusText, _status == "Running", LanguageChanged);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.ShowOverFullScreenApps();
        }
        // Activating alone does not bring back a minimized window on Windows.
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void LanguageChanged()
    {
        Texts.Use(_settings.Language);
        UpdateMenu();
        _settingsWindow?.Close();
        ShowSettings();
    }

    private async Task<Approval?> ConfirmAsync(ApprovalRequest request, CancellationToken cancelled)
    {
        var window = new ConfirmWindow(request, _settings);
        // The website went away or gave up: nobody is waiting for the answer.
        await using var registration = cancelled.Register(() => Dispatcher.UIThread.Post(window.Close));
        window.ShowOverFullScreenApps();
        window.Activate();
        return await window.Decision;
    }
}
