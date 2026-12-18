using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Duet;

// Exercises the actual WPF resources without starting Office, a model or the microphone.
internal static class LocaleVerification
{
    public static int Run(string path)
    {
        try
        {
            var en = I18n.Load("en-US");
            var zh = I18n.Load("zh-CN");
            static void Check(bool ok, string detail)
            {
                if (!ok) throw new InvalidDataException(detail);
            }
            Check(en.Keys.ToHashSet().SetEquals(zh.Keys), "Locale keys differ");
            foreach (var (key, text) in en)
                Check(CompositeFormat.Parse(text).MinimumArgumentCount ==
                      CompositeFormat.Parse(zh[key]).MinimumArgumentCount, key);
            Check(I18n.Resolve("auto", new CultureInfo("zh-SG")) == "zh-CN", "zh-SG");
            Check(I18n.Resolve("auto", new CultureInfo("de-DE")) == "en-US", "fallback");
            Check(Commands.Control(I18n.IsEnglish ? "Hold on a second." : "等一下") == "pause", "pause");
            Check(new Act("formula", Value:"=B7-C7").Label.Contains("=B7-C7"), "formula");
            Check(I18n.T("Logic.ProfitResult", I18n.IsEnglish ? "May" : "五月", I18n.IsEnglish ? 700000 : 70)
                .Contains(I18n.IsEnglish ? "$700,000" : "70"), "currency");
            var data = I18n.IsEnglish ? en : zh;
            foreach (var (key, value) in data)
                Check(Equals(System.Windows.Application.Current.Resources[key], value), key);
            var panel = new Panel { Testing = true };
            var home = new Desktop();
            Check(home.Title == data["Desktop.Title"] && panel.Title == data["Panel.Title"], "XAML titles");
            foreach (var extension in new[] { ".xlsx", ".pptx" })
            {
                using var input = typeof(Desktop).Assembly.GetManifestResourceStream($"Duet.{I18n.Locale}.Source{extension}");
                using var package = new ZipArchive(input!);
                Check(package.GetEntry(extension == ".xlsx" ? "xl/workbook.xml" : "ppt/presentation.xml") != null, extension);
            }
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                locale = I18n.Locale, count = en.Count, home = home.Title, classic = panel.Title,
                workbook = I18n.WorkbookName, deck = I18n.DeckName
            }));
            panel.Close();
            home.Close();
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(path, e.ToString());
            return 1;
        }
    }
}
