using System.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Performance4Signer;

public sealed record SiteItem(string Site, string State, bool IsBlocked)
{
    public string Host => new Uri(Site).Authority;
    public string RemoveLabel => $"{Texts.Get("Remove")} {Host}";
}

public partial class SettingsWindow : Window
{
    private static readonly string?[] Languages = [null, "cs", "en"];
    private readonly Settings _settings;

    public SettingsWindow() : this(new(), "", true, () => { }) { }

    public SettingsWindow(Settings settings, string status, bool running, Action languageChanged)
    {
        _settings = settings;
        InitializeComponent();
        Status.Text = status;
        Status.Classes.Add(running ? "good" : "bad");
        VersionText.Text = Texts.Get("Version", AppInfo.Version);
        LanguageBox.ItemsSource = new[] { Texts.Get("SystemLanguage"), "Čeština", "English" };
        LanguageBox.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, settings.Language));
        LanguageBox.SelectionChanged += (_, _) =>
        {
            if (Try(() => settings.Update(s => s.Language = Languages[LanguageBox.SelectedIndex]))) languageChanged();
        };
        Refresh();
    }

    private void Refresh()
    {
        StartAtLogin.IsChecked = Autostart.IsEnabled;
        DefaultName.Text = DefaultCertificateName();
        ClearDefault.IsVisible = _settings.DefaultCertificate is not null;
        Sites.ItemsSource = _settings.AllowedSites.Select(s => new SiteItem(s, Texts.Get("Allowed"), false))
            .Concat(_settings.BlockedSites.Select(s => new SiteItem(s, Texts.Get("Blocked"), true)))
            .OrderBy(s => s.Site).ToList();
        NoWebsites.IsVisible = _settings.AllowedSites.Count + _settings.BlockedSites.Count == 0;
    }

    private string DefaultCertificateName()
    {
        if (_settings.DefaultCertificate is null) return Texts.Get("None");
        try
        {
            return Certificates.List().FirstOrDefault(c => c.Thumbprint == _settings.DefaultCertificate)
                ?.GetNameInfo(X509NameType.SimpleName, false) ?? Texts.Get("NotAvailable");
        }
        catch (CryptographicException)
        {
            return Texts.Get("NotAvailable");
        }
    }

    private bool Try(Action change)
    {
        var ok = true;
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { ok = false; }
        Problem.IsVisible = !ok;
        Refresh();
        return ok;
    }

    private void OnStartAtLogin(object? sender, RoutedEventArgs e) => Try(() => Autostart.Set(StartAtLogin.IsChecked == true));

    private void OnClearDefault(object? sender, RoutedEventArgs e) => Try(() => _settings.Update(s => s.DefaultCertificate = null));

    private void OnRemoveSite(object? sender, RoutedEventArgs e)
    {
        var site = (string)((Button)sender!).Tag!;
        Try(() => _settings.Update(s => { s.AllowedSites.Remove(site); s.BlockedSites.Remove(site); }));
    }

    private void OnAbout(object? sender, RoutedEventArgs e) => ShowAbout(true);

    private void OnBack(object? sender, RoutedEventArgs e) => ShowAbout(false);

    private void ShowAbout(bool about)
    {
        AboutPage.IsVisible = about;
        SettingsPage.IsVisible = !about;
    }

    private async void OnOpen(object? sender, RoutedEventArgs e) =>
        await Launcher.LaunchUriAsync(new Uri((string)((Button)sender!).Tag!));

    private async void OnCopySupport(object? sender, RoutedEventArgs e)
    {
        IEnumerable<CertificateState> states = [];
        try { states = Certificates.List().Select(Certificates.StateOf).ToList(); }
        catch (CryptographicException) { }
        await Support.CopyAsync(CopyButton, states);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        if (AboutPage.IsVisible) ShowAbout(false);
        else Close();
    }
}
