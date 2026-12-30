using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Performance4Signer;

public sealed class CertificateItem(X509Certificate2 certificate)
{
    public X509Certificate2 Certificate => certificate;
    public CertificateState State { get; } = Certificates.StateOf(certificate);
    public bool IsUsable => State == CertificateState.Usable;
    public string Name { get; } = certificate.GetNameInfo(X509NameType.SimpleName, false);

    public string Detail => State switch
    {
        CertificateState.Usable => Texts.Get("Usable", certificate.GetNameInfo(X509NameType.SimpleName, true), Date(certificate.NotAfter)),
        CertificateState.Expired => Texts.Get("Expired", Date(certificate.NotAfter)),
        _ => Texts.Get(State.ToString()),
    };

    private static string Date(DateTime date) => date.ToString("d", Texts.Culture);
}

public partial class ConfirmWindow : Window
{
    private readonly ApprovalRequest _request;
    private readonly Settings _settings;

    private readonly TaskCompletionSource<Approval?> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What the user confirmed; null when they refused. The window then stays open and shows progress.</summary>
    public Task<Approval?> Decision => _decision.Task;

    private static readonly TimeSpan ReadingTime = TimeSpan.FromSeconds(1);
    private readonly Func<IReadOnlyList<X509Certificate2>> _certificates;
    private (string? Thumbprint, bool? MakeDefault) _before;
    private DispatcherTimer? _timeout;
    private int _shown;
    private bool _readable;
    private bool _pageChanged;

    public ConfirmWindow() : this(new("https://example.com", ["example.pdf"]), new()) { }

    public ConfirmWindow(ApprovalRequest request, Settings settings, Func<IReadOnlyList<X509Certificate2>>? certificates = null)
    {
        _certificates = certificates ?? Certificates.List;
        _request = request;
        _settings = settings;
        InitializeComponent();
        Site.Text = new Uri(request.Origin).Authority;
        var isNew = !settings.IsAllowed(request.Origin);
        SiteNotice.IsVisible = isNew || request.Repeated;
        SiteWarning.Text = Texts.Get(request.Repeated ? "RepeatedSite" : "NewSite");
        DocumentsHeading.Text = Texts.Get("Documents", request.Documents.Count);
        Documents.ItemsSource = request.Documents;
        BatchPin.IsVisible = request.Documents.Count > 1;
        MacNote.IsVisible = OperatingSystem.IsMacOS();
        Load();
        Activated += (_, _) => WaitUntilReadable();
        // The page changes after a click, so the second half of a double click would hit another button, such as Cancel.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount == 1) _pageChanged = false;
            e.Handled = _pageChanged;
        }, RoutingStrategies.Tunnel);
    }

    // A website could make the user click just where the window is about to appear.
    private void WaitUntilReadable()
    {
        var shown = ++_shown;
        _readable = false;
        UpdateSign();
        DispatcherTimer.RunOnce(() =>
        {
            if (shown != _shown) return;
            _readable = true;
            UpdateSign();
        }, ReadingTime);
    }

    private void UpdateSign() => SignButton.IsEnabled = _readable && Selected is { IsUsable: true };

    private void Load()
    {
        List<CertificateItem> items = [];
        string? message = null;
        try
        {
            items = _certificates().Select(c => new CertificateItem(c)).ToList();
            if (items.Count == 0) message = "NoCertificates";
        }
        catch (CryptographicException)
        {
            message = "StoreFailed";
        }

        List.ItemsSource = items;
        var usable = items.Where(i => i.IsUsable).ToList();
        var preferred = usable.FirstOrDefault(i => i.Certificate.Thumbprint == _settings.DefaultCertificate);
        if (message is null && preferred is null && _settings.DefaultCertificate is not null) message = "DefaultMissing";
        List.SelectedItem = preferred ?? (usable.Count == 1 ? usable[0] : null);
        ShowMessage(message);
        UpdateButtons();
    }

    private CertificateItem? Selected => List.SelectedItem as CertificateItem;

    private void OnSelected(object? sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        UpdateSign();
        var chosen = Selected is { IsUsable: true } ? Selected : null;
        UseButton.IsEnabled = MakeDefault.IsEnabled = chosen is not null;
        SignerName.Text = chosen?.Name ?? Texts.Get("NoneChosen");
        SignerDetail.Text = chosen?.Detail;
        ChangeButton.Content = Texts.Get(chosen is null ? "Choose" : "Change");
        MakeDefault.IsChecked = Selected is { } item && item.Certificate.Thumbprint == _settings.DefaultCertificate;
    }

    private void OnSign(object? sender, RoutedEventArgs e)
    {
        if (!SignButton.IsEnabled || Selected is not { } item) return;
        // Signing does not depend on remembering the site.
        TrySave(s =>
        {
            s.AllowedSites.Add(_request.Origin);
            if (MakeDefault.IsChecked == true) s.DefaultCertificate = item.Certificate.Thumbprint;
            else if (s.DefaultCertificate == item.Certificate.Thumbprint) s.DefaultCertificate = null;
        });
        ShowProgress(new Approval(item.Certificate), item.Name);
    }

    private void ShowProgress(Approval approval, string name)
    {
        ProgressName.Text = name;
        ProgressSite.Text = Site.Text;
        Bar.Maximum = _request.Documents.Count;
        Bar.IsIndeterminate = _request.Documents.Count == 1;
        // The PIN prompt of the system must not end up behind this window.
        Topmost = false;
        ShowPage(ProgressPage);
        approval.Changed += () => Dispatcher.UIThread.Post(() => Update(approval));
        Closed += (_, _) => approval.End();
        _timeout = new DispatcherTimer(LocalServer.SessionLifetime, DispatcherPriority.Normal, (_, _) => Close());
        _timeout.Start();
        Update(approval);
        _decision.TrySetResult(approval);
    }

    private void Update(Approval approval)
    {
        if (DonePage.IsVisible) return;
        if (approval.Signed >= _request.Documents.Count)
        {
            var created = _request.Documents.Count == 1 ? "Created" : "CreatedMany";
            DoneTitle.Text = Texts.Get(created);
            DoneNote.Text = Texts.Get(created + "Note");
            ShowPage(DonePage);
            Countdown.Classes.Add("running");
            DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(3));
            return;
        }
        if (approval.Ended)
        {
            Close();
            return;
        }
        // The server counts the time from the last signature too.
        _timeout!.Stop();
        _timeout.Start();
        ProgressTitle.Text = Texts.Get("Signing", Math.Min(approval.Signed + 1, _request.Documents.Count), _request.Documents.Count);
        Bar.Value = approval.Signed;
    }

    private void ShowPage(Control page)
    {
        _pageChanged = true;
        foreach (var other in new Control[] { ConfirmPage, PickerPage, HelpPage, ProgressPage, DonePage }) other.IsVisible = other == page;
    }

    private void OnChange(object? sender, RoutedEventArgs e)
    {
        _before = (Selected?.Certificate.Thumbprint, MakeDefault.IsChecked);
        ShowPage(PickerPage);
    }

    private void OnBack(object? sender, RoutedEventArgs e) => LeavePicker();

    // Without "Use" nothing changes, even if the list was reloaded meanwhile.
    private void LeavePicker()
    {
        List.SelectedItem = List.ItemsSource!.Cast<CertificateItem>().FirstOrDefault(i => i.Certificate.Thumbprint == _before.Thumbprint);
        MakeDefault.IsChecked = _before.MakeDefault;
        ShowPage(ConfirmPage);
    }

    private void OnHelpBack(object? sender, RoutedEventArgs e) => ShowPage(PickerPage);

    private void OnUse(object? sender, RoutedEventArgs e)
    {
        ShowPage(ConfirmPage);
        WaitUntilReadable();
    }

    private void OnHelp(object? sender, RoutedEventArgs e) => ShowPage(HelpPage);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        if (HelpPage.IsVisible) ShowPage(PickerPage);
        else if (PickerPage.IsVisible) LeavePicker();
        else Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _timeout?.Stop();
        _decision.TrySetResult(null);
    }

    private void ShowMessage(string? key)
    {
        Message.Text = PickerMessage.Text = key is null ? null : Texts.Get(key);
        Message.IsVisible = PickerMessage.IsVisible = key is not null;
    }

    private void OnBlock(object? sender, RoutedEventArgs e)
    {
        if (TrySave(s => { s.AllowedSites.Remove(_request.Origin); s.BlockedSites.Add(_request.Origin); })) Close();
    }

    private bool TrySave(Action<Settings> change)
    {
        try
        {
            _settings.Update(change);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowMessage("SaveFailed");
            return false;
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnReload(object? sender, RoutedEventArgs e)
    {
        Load();
        ShowPage(PickerPage);
    }

    private async void OnCopySupport(object? sender, RoutedEventArgs e) =>
        await Support.CopyAsync(CopyButton, List.ItemsSource!.Cast<CertificateItem>().Select(i => i.State));
}
