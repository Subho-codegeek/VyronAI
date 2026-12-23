using System.Globalization;
using Microsoft.UI.Xaml.Markup;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Vyron.Desktop;

/// <summary>Resource lookup for XAML places where x:Uid can't reach, e.g. style setters: {local:Localized Key=Common_On}.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class LocalizedExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    protected override object ProvideValue() => Loc.Get(Key);
}

/// <summary>Localized strings for code (XAML uses x:Uid). Keys live in Strings/&lt;language&gt;/Resources.resw.</summary>
public static class Loc
{
    private static readonly Lazy<ResourceLoader> Loader = new(() => new ResourceLoader());

    public static string Get(string key)
    {
        var value = Loader.Value.GetString(key);
        return string.IsNullOrEmpty(value) ? key : value;
    }

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>Chooses the singular or plural form: keys "&lt;key&gt;_One" and "&lt;key&gt;_Other".</summary>
    public static string Plural(string key, long count, params object?[] extra) =>
        string.Format(CultureInfo.CurrentCulture, Get(count == 1 ? key + "_One" : key + "_Other"), [count, .. extra]);
}
