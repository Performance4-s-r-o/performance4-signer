using System.Globalization;
using System.Reflection;
using System.Resources;

namespace Performance4Signer;

public static class AppInfo
{
    public static readonly string Version = typeof(AppInfo).Assembly.GetName().Version!.ToString(3);
}

public static class Texts
{
    private static readonly ResourceManager Resources = new("Performance4Signer.Strings", Assembly.GetExecutingAssembly());
    private static readonly CultureInfo System = CultureInfo.CurrentUICulture;

    public static CultureInfo Culture { get; private set; } = System;

    public static void Use(string? language) => Culture = language is null ? System : new CultureInfo(language);

    public static string Get(string key, params object[] args)
    {
        var text = Resources.GetString(key, Culture) ?? throw new MissingManifestResourceException(key);
        return args.Length == 0 ? text : string.Format(Culture, text, args);
    }
}

/// <summary><c>{l:T Key}</c> in XAML.</summary>
public sealed class T(string key)
{
    public object ProvideValue(IServiceProvider _) => Texts.Get(key);
}
