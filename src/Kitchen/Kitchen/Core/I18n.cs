using System.Globalization;
using System.Text.Json;

namespace Kitchen.Core;

/// <summary>
/// Every string the interface shows comes from here: no literal is written in a view. The strings live in
/// <c>I18n/*.json</c>, embedded in the assembly, one file per culture; adding a language is adding a file.
/// </summary>
/// <remarks>
/// The lookup is intentionally tiny (a flat key/value dictionary parsed with <see cref="JsonDocument"/>, which is
/// trimming- and Native AOT-safe). Missing keys fall back to the neutral file and then to the key itself, so a
/// half-translated language never blanks the interface.
/// </remarks>
public static class I18n
{
    private const string Neutral = "zh-Hans";

    private static readonly Dictionary<string, string> Primary = Load(CurrentCulture()) ?? Load(Neutral) ?? [];
    private static readonly Dictionary<string, string> Fallback = Load(Neutral) ?? [];

    /// <summary>The culture the interface is showing in.</summary>
    public static string Culture { get; private set; } = CurrentCulture();

    /// <summary>The text for a key.</summary>
    public static string T(string key) =>
        Primary.TryGetValue(key, out string? text) ? text : Fallback.TryGetValue(key, out string? fallback) ? fallback : key;

    /// <summary>The text for a key, with positional arguments.</summary>
    public static string T(string key, params object?[] args)
    {
        string format = T(key);
        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }

    /// <summary>Switches the language at run time; views that read <see cref="Culture"/> in a lambda follow.</summary>
    public static void Use(string culture)
    {
        Culture = culture;
    }

    private static string CurrentCulture()
    {
        string name = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return name == "zh" ? "zh-Hans" : "en";
    }

    private static Dictionary<string, string>? Load(string culture)
    {
        using Stream? stream = typeof(I18n).Assembly.GetManifestResourceStream("Kitchen.I18n." + culture + ".json");
        if (stream is null)
            return null;
        using JsonDocument document = JsonDocument.Parse(stream);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
                map[property.Name] = property.Value.GetString() ?? string.Empty;
        }

        return map;
    }
}
