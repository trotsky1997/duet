using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;

namespace Duet;

internal static class I18n
{
    static readonly string FileName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Duet", "language.txt");
    static readonly CultureInfo SystemLanguage = CultureInfo.CurrentUICulture;
    static Dictionary<string, string> strings = new(StringComparer.Ordinal);

    public static string Preference { get; private set; } = "auto";
    public static string Locale { get; private set; } = "en-US";
    public static bool IsEnglish => Locale == "en-US";
    public static string WorkbookName => T("Logic.Workbook");
    public static string DeckName => T("Logic.Brief");

    public static bool IsSupported(string? value) => value is "auto" or "zh-CN" or "en-US";

    internal static string Resolve(string value, CultureInfo system) => value switch
    {
        "zh-CN" or "en-US" => value,
        _ => system.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en-US"
    };

    static string ReadPreference()
    {
        try
        {
            string saved = File.ReadAllText(FileName).Trim();
            if (IsSupported(saved)) return saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return "auto";
    }

    public static void SavePreference(string preference)
    {
        if (!IsSupported(preference)) throw new ArgumentException(nameof(preference));
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        string temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, preference);
            File.Move(temp, FileName, true);
            Preference = preference;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static Dictionary<string, string> Load(string language)
    {
        var assembly = typeof(I18n).Assembly;
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in assembly.GetManifestResourceNames().Where(n =>
            n.StartsWith("Duet.Locales.", StringComparison.Ordinal) &&
            n.EndsWith("." + language + ".json", StringComparison.Ordinal)))
        {
            using var file = assembly.GetManifestResourceStream(name)!;
            using var json = JsonDocument.Parse(file);
            foreach (var entry in json.RootElement.EnumerateObject())
            {
                if (entry.Value.GetString() is not { Length: > 0 } value || !table.TryAdd(entry.Name, value))
                    throw new InvalidDataException($"{name} / {entry.Name}");
            }
        }
        if (table.Count == 0) throw new InvalidDataException(language);
        return table;
    }

    public static void Initialize(string? language)
    {
        Preference = ReadPreference();
        Locale = Resolve(language ?? Preference, SystemLanguage);
        // UI text follows Duet. Leave the user's regional number format and Office settings alone.
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(Locale);
        strings = Load(Locale);
        if (!IsEnglish)
            foreach (var pair in Load("en-US")) strings.TryAdd(pair.Key, pair.Value);
    }

    public static void Install(ResourceDictionary resources)
    {
        foreach (var pair in strings) resources[pair.Key] = pair.Value;
    }

    public static string T(string key, params object?[] args)
    {
        var pattern = strings[key];
        return args.Length == 0 ? pattern : string.Format(CultureInfo.CurrentUICulture, pattern, args);
    }
}
