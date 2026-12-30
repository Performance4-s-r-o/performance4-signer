using Avalonia.Input;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Performance4Signer.Tests;

[assembly: AvaloniaTestApplication(typeof(WindowTests))]
// Texts.Culture is global.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Performance4Signer.Tests;

public class WindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static async Task Readable(ConfirmWindow window)
    {
        for (var i = 0; i < 100 && !window.SignButton.IsEnabled; i++) await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.True(window.SignButton.IsEnabled);
    }

    private static Settings NewSettings() => Settings.Load(Path.Combine(Directory.CreateTempSubdirectory().FullName, "settings.json"));

    // Set P4SIGNER_SCREENSHOTS to a folder to look at the windows.
    private static void Capture(Window window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("P4SIGNER_SCREENSHOTS") is { Length: > 0 } folder)
            frame.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    private static CertificateItem[] Items() =>
        [new(TestData.Ec()), new(TestData.Rsa()), new(TestData.Rsa(days: -1))];

    [AvaloniaTheory]
    [InlineData("cs")]
    [InlineData("en")]
    public async Task Confirming_needs_a_chosen_certificate_and_remembers_the_site(string language)
    {
        Texts.Use(language);
        var settings = NewSettings();
        var window = new ConfirmWindow(new("https://firma.sharepoint.com", ["Smlouva o dílo.pdf", "Příloha č. 1.pdf"]), settings, () => []);
        var items = Items();
        window.List.ItemsSource = items;
        window.List.SelectedItem = null;
        window.Show();
        Assert.False(window.SignButton.IsEnabled);
        Assert.True(window.SiteNotice.IsVisible);

        window.List.SelectedItem = items[2];
        Assert.False(window.SignButton.IsEnabled);
        window.List.SelectedItem = items[0];
        // Too early: the click may have been meant for the website.
        Assert.False(window.SignButton.IsEnabled);
        window.SignButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(window.Decision.IsCompleted);
        await Readable(window);
        Assert.True(window.SignButton.IsEnabled);
        Capture(window, $"confirm-{language}");
        window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Capture(window, $"confirm-dark-{language}");
        window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        window.ChangeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.PickerPage.IsVisible);
        Capture(window, $"picker-{language}");
        window.List.SelectedItem = items[1];
        window.BackButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.ConfirmPage.IsVisible);
        Assert.Same(items[0], window.List.SelectedItem);
        window.ChangeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.ConfirmPage.IsVisible);
        window.MakeDefault.IsChecked = true;
        await Readable(window);
        window.SignButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var approval = await window.Decision;
        Assert.Same(items[0].Certificate, approval!.Certificate);
        Assert.True(window.ProgressPage.IsVisible);
        approval.AddSigned();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, window.Bar.Value);
        Capture(window, $"progress-{language}");
        window.Close();
        Assert.True(approval.Ended);
        Assert.True(settings.IsAllowed("https://firma.sharepoint.com"));
        Assert.Equal(items[0].Certificate.Thumbprint, settings.DefaultCertificate);
    }

    [AvaloniaFact]
    public async Task Blocking_and_closing_approve_nothing()
    {
        Texts.Use("cs");
        var settings = NewSettings();
        var window = new ConfirmWindow(new("https://a.cz", ["a.pdf"]), settings, () => []);
        window.Show();
        window.Close();
        Assert.Null(await window.Decision);
        Assert.False(settings.IsAllowed("https://a.cz"));

        window = new ConfirmWindow(new("https://a.cz", ["a.pdf"]), settings, () => []);
        window.ShowOverFullScreenApps();
        Assert.True(window.IsVisible);
        window.BlockButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Null(await window.Decision);
        Assert.True(settings.IsBlocked("https://a.cz"));
    }

    [AvaloniaFact]
    public void Allowed_site_can_be_blocked_once_it_asks_again_after_a_refusal()
    {
        Texts.Use("cs");
        var settings = NewSettings();
        settings.Update(s => s.AllowedSites.Add("https://a.cz"));
        Assert.False(new ConfirmWindow(new("https://a.cz", ["a.pdf"]), settings, () => []).SiteNotice.IsVisible);
        var window = new ConfirmWindow(new("https://a.cz", ["a.pdf"], Repeated: true), settings, () => []);
        window.Show();
        Assert.True(window.SiteNotice.IsVisible);
        Assert.Equal(Texts.Get("RepeatedSite"), window.SiteWarning.Text);
        Capture(window, "repeated-cs");
        window.HelpPage.IsVisible = true;
        window.ConfirmPage.IsVisible = false;
        Capture(window, "help-cs");
        window.Close();
    }

    [AvaloniaFact]
    public void Long_list_of_documents_scrolls_and_leaves_the_buttons_in_place()
    {
        Texts.Use("cs");
        var settings = NewSettings();
        settings.Update(s => s.AllowedSites.Add("https://a.cz"));
        var names = Enumerable.Range(1, 200).Select(i => $"Faktura 2026-{i:000}{(i == 2 ? " s velmi dlouhým názvem, který se nevejde na jeden řádek okna" : "")}.pdf").ToList();
        var window = new ConfirmWindow(new("https://a.cz", names), settings, () => [TestData.Ec()]);
        window.Show();
        Capture(window, "many-cs");
        Assert.True(window.DocumentsScroll.Extent.Height > window.DocumentsScroll.Viewport.Height);
        Assert.True(window.SignButton.TranslatePoint(new(0, window.SignButton.Bounds.Height), window)!.Value.Y < window.Height);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1, "Podpis vytvořen")]
    [InlineData(2, "Podpisy vytvořeny")]
    public async Task Finished_batch_shows_the_result_and_closes_by_itself(int documents, string title)
    {
        Texts.Use("cs");
        var window = new ConfirmWindow(new("https://a.cz", Enumerable.Repeat("a.pdf", documents).ToList()), NewSettings(), () => [TestData.Ec()]);
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.SetResult();
        window.Show();
        await Readable(window);
        window.SignButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var approval = await window.Decision;
        for (var i = 0; i < documents; i++) approval!.AddSigned();
        approval!.End();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(window.DonePage.IsVisible);
        Assert.Equal(title, window.DoneTitle.Text);
        // Only for the picture: the ring is then partly gone.
        if (Environment.GetEnvironmentVariable("P4SIGNER_SCREENSHOTS") is not null) await Task.Delay(1000, TestContext.Current.CancellationToken);
        Capture(window, $"done-{documents}-cs");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
    }

    private static void Click(Window window, Control button, int times, RawInputModifiers keys = RawInputModifiers.None)
    {
        window.CaptureRenderedFrame();
        var at = button.TranslatePoint(new(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at, keys);
        for (var i = 0; i < times; i++)
        {
            window.MouseDown(at, MouseButton.Left, keys);
            window.MouseUp(at, MouseButton.Left, keys);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        window.CaptureRenderedFrame();
    }

    [AvaloniaFact]
    public async Task Double_click_does_not_reach_the_next_page()
    {
        var window = new ConfirmWindow(new("https://a.cz", ["a.pdf"]), NewSettings(), () => [TestData.Ec()]);
        window.Show();
        await Readable(window);
        Click(window, window.ChangeButton, 1);
        Click(window, window.UseButton, 2);
        Assert.False(window.Decision.IsCompleted);
        Assert.False(window.SignButton.IsEnabled);
        await Readable(window);
        Click(window, window.SignButton, 2);
        Assert.False((await window.Decision)!.Ended);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Impatient_clicking_signs_once_the_button_is_ready()
    {
        var window = new ConfirmWindow(new("https://a.cz", ["a.pdf"]), NewSettings(), () => [TestData.Ec()]);
        window.Show();
        for (var i = 0; i < 100 && !window.Decision.IsCompleted; i++)
        {
            Click(window, window.SignButton, 1);
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
        Assert.False((await window.Decision)!.Ended);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(RawInputModifiers.Control)]
    [InlineData(RawInputModifiers.Meta)]
    public void Language_cannot_be_unselected(RawInputModifiers keys)
    {
        var window = new SettingsWindow(NewSettings(), "", true, () => { });
        window.Show();
        window.CaptureRenderedFrame();
        Click(window, window.LanguageBox.ContainerFromIndex(0)!, 1, keys);
        Assert.Equal(0, window.LanguageBox.SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public void Settings_window_lists_sites()
    {
        Texts.Use("cs");
        var settings = NewSettings();
        settings.Update(s => { s.AllowedSites.Add("https://firma.sharepoint.com"); s.BlockedSites.Add("https://b.cz"); });
        var window = new SettingsWindow(settings, Texts.Get("Running"), true, () => { });
        window.Show();
        Capture(window, "settings-cs");
        window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Capture(window, "settings-dark-cs");
        Assert.Equal(2, window.Sites.ItemCount);
        window.AboutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.AboutPage.IsVisible);
        Capture(window, "about-cs");
        window.BackButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.SettingsPage.IsVisible);
    }

    [Theory]
    [InlineData("cs", "Platnost skončila")]
    [InlineData("en", "Expired on")]
    public void Every_certificate_has_a_description(string language, string expired)
    {
        Texts.Use(language);
        var items = Items();
        Assert.Contains(items[0].Certificate.NotAfter.ToString("d", Texts.Culture), items[0].Detail);
        Assert.Equal($"{expired} {items[2].Certificate.NotAfter.ToString("d", Texts.Culture)}", items[2].Detail);
        foreach (var state in Enum.GetNames<CertificateState>()) Assert.NotEmpty(Texts.Get(state, "a", "b"));
    }

    [Fact]
    public void Czech_and_english_have_the_same_keys()
    {
        string[] Keys(string file) => XDocument.Load(Path.Combine(Source(), file)).Descendants("data").Select(d => d.Attribute("name")!.Value).Order().ToArray();
        Assert.Equal(Keys("Strings.resx"), Keys("Strings.cs.resx"));
    }

    private static string Source([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "src");
}
