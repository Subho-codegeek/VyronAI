using System.Globalization;
using Vyron.Core.Abstractions;

namespace Vyron.Desktop.Services;

public sealed record LanguageOption(string? Tag, string NativeName);

/// <summary>
/// UI language preference. Stored in its own file because it must be applied in Program.Main, before
/// any XAML or resources load, while the settings database is only opened later.
/// </summary>
public sealed class LanguageService(IAppPaths paths)
{
    public static readonly IReadOnlyList<string> SupportedTags = ["en-US", "hi", "es", "de", "fr", "pt-BR", "ja", "zh-Hans"];

    public IReadOnlyList<LanguageOption> Options { get; } =
    [
        new(null, Loc.Get("Language_System")),
        .. SupportedTags.Select(tag => new LanguageOption(tag, Capitalize(CultureInfo.GetCultureInfo(tag).NativeName))),
    ];

    public string? Current { get; } = ReadPreference(paths.DataDirectory);

    public void Save(string? tag)
    {
        var file = PreferenceFile(paths.DataDirectory);
        if (tag is null)
        {
            File.Delete(file);
        }
        else if (SupportedTags.Contains(tag))
        {
            File.WriteAllText(file, tag);
        }
    }

    /// <summary>Applies the saved language to resources and .NET formatting. Call before the UI is created.</summary>
    public static void ApplyAtStartup(string dataDirectory)
    {
        if (ReadPreference(dataDirectory) is not { } tag)
        {
            return;
        }
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = tag;
        var culture = CultureInfo.GetCultureInfo(tag);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private static string? ReadPreference(string dataDirectory)
    {
        try
        {
            var file = PreferenceFile(dataDirectory);
            var tag = File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            return tag is not null && SupportedTags.Contains(tag) ? tag : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string PreferenceFile(string dataDirectory) => Path.Combine(dataDirectory, "language");

    private static string Capitalize(string name) =>
        name.Length > 0 ? char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..] : name;
}
