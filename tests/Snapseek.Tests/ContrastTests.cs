using System.Globalization;
using System.Xml.Linq;

namespace Snapseek.Tests;

/// <summary>WCAG 2.1 contrast checks on the theme files (AA: 4.5:1 for text, 3:1 for large text and icons).</summary>
public class ContrastTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static string RepoRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Snapseek.sln")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("Repository root not found");
        }
    }

    public static Dictionary<string, (double R, double G, double B, double A)> LoadColors(string theme)
    {
        var document = XDocument.Load(Path.Combine(RepoRoot, "src", "Snapseek.App", "Themes", theme));
        var colors = new Dictionary<string, (double, double, double, double)>();
        foreach (var element in document.Root!.Elements())
        {
            var key = (string?)element.Attribute(X + "Key");
            if (key is null)
            {
                continue;
            }

            var text = element.Name.LocalName == "Color" ? element.Value : (string?)element.Attribute("Color");
            if (text is null)
            {
                continue;
            }

            if (text.StartsWith("{StaticResource ", StringComparison.Ordinal))
            {
                colors[key] = colors[text["{StaticResource ".Length..^1]];
                continue;
            }

            colors[key] = Parse(text);
        }

        // Panel gradient: test against both ends.
        return colors;
    }

    private static (double R, double G, double B, double A) Parse(string hex)
    {
        var value = uint.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return hex.Length == 9
            ? (((value >> 16) & 0xFF) / 255.0, ((value >> 8) & 0xFF) / 255.0, (value & 0xFF) / 255.0, (value >> 24) / 255.0)
            : (((value >> 16) & 0xFF) / 255.0, ((value >> 8) & 0xFF) / 255.0, (value & 0xFF) / 255.0, 1.0);
    }

    private static (double R, double G, double B, double A) Over((double R, double G, double B, double A) top, (double R, double G, double B, double A) bottom) =>
        (top.R * top.A + bottom.R * (1 - top.A), top.G * top.A + bottom.G * (1 - top.A), top.B * top.A + bottom.B * (1 - top.A), 1);

    private static double Luminance((double R, double G, double B, double A) c)
    {
        static double Channel(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    public static double Ratio((double R, double G, double B, double A) a, (double R, double G, double B, double A) b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    public static IEnumerable<object[]> Themes() => Directory
        .GetFiles(Path.Combine(RepoRoot, "src", "Snapseek.App", "Themes"), "Sonar.*.xaml")
        .Select(f => new object[] { Path.GetFileName(f) });

    [Theory]
    [MemberData(nameof(Themes))]
    public void TextMeetsAaOnPanelAndSelection(string theme)
    {
        var c = LoadColors(theme);
        foreach (var panel in new[] { c["PanelTopColor"], c["PanelBottomColor"] })
        {
            var selected = Over(c["SelectionBrush"], panel);
            var hover = Over(c["HoverBrush"], panel);
            var chip = Over(c["ChipBackgroundBrush"], panel);

            Assert.True(Ratio(c["TextColor"], panel) >= 4.5, $"{theme}: text on panel");
            Assert.True(Ratio(c["TextSecondaryColor"], panel) >= 4.5, $"{theme}: secondary text on panel {Ratio(c["TextSecondaryColor"], panel):F2}");
            Assert.True(Ratio(c["TextSecondaryColor"], hover) >= 4.5, $"{theme}: secondary text on hover");
            Assert.True(Ratio(c["HighlightBrush"], panel) >= 4.5, $"{theme}: highlight on panel {Ratio(c["HighlightBrush"], panel):F2}");
            Assert.True(Ratio(c["TextColor"], selected) >= 4.5, $"{theme}: text on selection {Ratio(c["TextColor"], selected):F2}");
            Assert.True(Ratio(c["HighlightBrush"], selected) >= 4.5, $"{theme}: highlight on selection {Ratio(c["HighlightBrush"], selected):F2}");
            Assert.True(Ratio(c["SelectedSecondaryBrush"], selected) >= 4.5, $"{theme}: folder on selection {Ratio(c["SelectedSecondaryBrush"], selected):F2}");
            Assert.True(Ratio(c["ChipTextBrush"], chip) >= 4.5, $"{theme}: chip text {Ratio(c["ChipTextBrush"], chip):F2}");
            Assert.True(Ratio(c["AccentBrush"], panel) >= 3.0, $"{theme}: accent glyphs on panel {Ratio(c["AccentBrush"], panel):F2}");
            Assert.True(Ratio(c["AccentLightBrush"], selected) >= 3.0, $"{theme}: enter glyph on selection");
        }
    }

    [Fact]
    public void BrandColorsMatchTheSpecification()
    {
        var c = LoadColors("Sonar.Dark.xaml");

        Assert.Equal(Parse("#1FE2C4"), c["AccentColor"]);
        Assert.Equal(Parse("#7DFFE8"), c["AccentLightColor"]);
        Assert.Equal(Parse("#0A8E7D"), c["AccentDarkColor"]);
        Assert.Equal(Parse("#03201B"), c["OnAccentColor"]);
        Assert.Equal(Parse("#152021"), c["PanelTopColor"]);
        Assert.Equal(Parse("#0F1718"), c["PanelBottomColor"]);
        Assert.Equal(Parse("#F6F5FA"), c["TextColor"]);
        Assert.Equal(Parse("#8A8A99"), c["TextSecondaryColor"]);
        Assert.InRange(c["SeparatorBrush"].A, 0.06, 0.08);
        Assert.InRange(c["SelectionBrush"].A, 0.28, 0.32);
        Assert.True(Ratio(c["OnAccentColor"], c["AccentColor"]) >= 4.5, "logo dot on accent");
    }
}
