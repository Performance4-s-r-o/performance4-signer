using System.Text.Json;

namespace Performance4Signer;

/// <summary>Per-user settings, one JSON file. Every change is saved at once.</summary>
public sealed class Settings
{
    public HashSet<string> AllowedSites { get; set; } = [];
    public HashSet<string> BlockedSites { get; set; } = [];
    public string? DefaultCertificate { get; set; }
    /// <summary>"cs", "en" or null for the system language.</summary>
    public string? Language { get; set; }
    /// <summary>The installed app has already turned on its start after sign-in; from now on only the user changes it.</summary>
    public bool StartAtLoginDecided { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private string _path = "";
    private bool _unread;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Performance4Signer", "settings.json");

    public static Settings Load(string path)
    {
        Settings settings;
        var unread = false;
        try { settings = JsonSerializer.Deserialize<Settings>(Read(path)) ?? new(); }
        // A missing or damaged file means defaults: every site is then unknown and has to ask again.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException) { settings = new(); }
        // Still locked: saving would replace a good file, blocked sites included.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { settings = new(); unread = true; }
        // Edited by hand: null lists, a wrong site or an unknown language must not stop the app.
        settings.AllowedSites ??= [];
        settings.BlockedSites ??= [];
        settings.AllowedSites.RemoveWhere(s => !LocalServer.IsWebsite(s));
        settings.BlockedSites.RemoveWhere(s => !LocalServer.IsWebsite(s));
        if (settings.Language is not ("cs" or "en")) settings.Language = null;
        settings._path = path;
        settings._unread = unread;
        return settings;
    }

    private static string Read(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            // A backup or an antivirus holds a file for a moment only.
            catch (IOException e) when (e is not (FileNotFoundException or DirectoryNotFoundException) && attempt < 10) { Thread.Sleep(200); }
        }
    }

    // Read by server threads, changed by the UI thread.
    public bool IsBlocked(string site) { lock (this) return BlockedSites.Contains(site); }
    public bool IsAllowed(string site) { lock (this) return AllowedSites.Contains(site); }

    /// <summary>When saving fails, the change still holds until the app quits.</summary>
    public void Update(Action<Settings> change)
    {
        lock (this)
        {
            change(this);
            if (_unread) throw new IOException("The settings could not be read.");
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(this, Json));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
    }
}
