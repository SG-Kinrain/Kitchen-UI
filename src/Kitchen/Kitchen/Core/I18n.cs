using System.Globalization;
using System.Text.Json;
using Fuju;

namespace Kitchen.Core;

/// <summary>
/// Every string the interface shows comes from here: no literal is written in a view. The strings live in
/// <c>I18n/*.json</c>, embedded in the assembly, one file per culture; adding a language is adding a file.
/// </summary>
/// <remarks>
/// The lookup is intentionally tiny (a flat key/value dictionary parsed with <see cref="JsonDocument"/>, which is
/// trimming- and Native AOT-safe). Missing keys fall back to the neutral file and then to the key itself, so a
/// half-translated language never blanks the interface. <see cref="Culture"/> is reactive state via <see cref="Signal{T}"/>,
/// so switching language at run time immediately updates every view that reads <see cref="T(string)"/> inside a lambda.
/// </remarks>
public static class I18n
{
    private const string Neutral = "zh-Hans";

    private static readonly Dictionary<string, Dictionary<string, string>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Fallback = LoadOrEmpty(Neutral);
    private static readonly Signal<string> CultureSignal = new(DetectCulture());

    private static Dictionary<string, string> _primary = LoadOrFallback(CultureSignal.Value);

    /// <summary>Supported culture codes bundled with the application.</summary>
    public static readonly string[] SupportedCultures = ["zh-Hans", "en"];

    /// <summary>The culture the interface is showing in. Reading this inside a Fuju binding subscribes to language switches.</summary>
    public static string Culture => CultureSignal.Value;

    /// <summary>The text for a key.</summary>
    public static string T(string key)
    {
        _ = CultureSignal.Value;
        return _primary.TryGetValue(key, out string? text)
            ? text
            : Fallback.TryGetValue(key, out string? fallback) ? fallback : key;
    }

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

    /// <summary>Switches the language at run time and notifies every subscribed binding.</summary>
    public static void Use(string culture)
    {
        string normalized = Normalize(culture);
        _primary = LoadOrFallback(normalized);
        CultureSignal.Value = normalized;
    }

    /// <summary>Cycles between bundled languages (zh-Hans ↔ en).</summary>
    public static void Toggle() => Use(Culture == "zh-Hans" ? "en" : "zh-Hans");

    private static string DetectCulture()
    {
        string? env = Environment.GetEnvironmentVariable("KITCHEN_UI_LANG");
        if (!string.IsNullOrWhiteSpace(env))
            return Normalize(env);

        string name = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return name == "zh" ? "zh-Hans" : "en";
    }

    private static string Normalize(string culture) =>
        culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-Hans" : "en";

    private static Dictionary<string, string> LoadOrFallback(string culture) =>
        Load(culture) ?? Fallback;

    private static Dictionary<string, string> LoadOrEmpty(string culture) =>
        Load(culture) ?? [];

    private static Dictionary<string, string>? Load(string culture)
    {
        if (Cache.TryGetValue(culture, out Dictionary<string, string>? cached))
            return cached;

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

        Cache[culture] = map;
        return map;
    }
}
