using Snapseek.Core.Settings;

namespace Snapseek.Tests;

public class SettingsTests
{
    [Theory]
    [InlineData("Alt + Space", HotkeyModifiers.Alt, 0x20)]
    [InlineData("ctrl+alt+K", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x4B)]
    [InlineData("Win + Shift + F12", HotkeyModifiers.Windows | HotkeyModifiers.Shift, 0x7B)]
    [InlineData("Control + `", HotkeyModifiers.Control, 0xC0)]
    public void ParsesHotkeys(string text, HotkeyModifiers modifiers, int key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(new HotkeyGesture(modifiers, key), gesture);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Space")]
    [InlineData("Alt")]
    [InlineData("Alt + Space + K")]
    [InlineData("Alt + Banana")]
    public void RejectsInvalidHotkeys(string text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void HotkeyTextRoundTripsInCanonicalOrder()
    {
        var gesture = new HotkeyGesture(HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Windows, 0x20);

        Assert.Equal("Ctrl + Win + Alt + Shift + Space", gesture.ToString());
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var parsed));
        Assert.Equal(gesture, parsed);
        Assert.Equal("Alt + Space", HotkeyGesture.Default.ToString());
    }

    [Fact]
    public void AlternativesAreValidAndDifferFromDefault()
    {
        Assert.All(HotkeyGesture.Alternatives, g => Assert.True(g.IsValid));
        Assert.DoesNotContain(HotkeyGesture.Default, HotkeyGesture.Alternatives);
    }

    [Fact]
    public void SettingsRoundTripThroughJson()
    {
        using var tree = new TempTree();
        var file = tree.Path(@"cfg\settings.json");
        var settings = new AppSettings
        {
            Hotkey = "Ctrl + Alt + Space",
            StartWithWindows = true,
            Theme = ThemeMode.Light,
            ExcludedPaths = new() { @"D:\Archive" },
            ExcludedNames = new() { "dist" },
            IncludeHidden = true,
            RescanIntervalMinutes = 30,
        };

        SettingsStore.Save(settings, file);
        var loaded = SettingsStore.Load(file);

        Assert.Equal(SettingsStore.Serialize(settings), SettingsStore.Serialize(loaded));
        Assert.Contains("\"theme\": \"Light\"", File.ReadAllText(file));
        Assert.Equal(new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x20), loaded.HotkeyGesture);
    }

    [Fact]
    public void MissingSettingsGiveDefaults()
    {
        using var tree = new TempTree();

        var settings = SettingsStore.Load(tree.Path("none.json"));

        Assert.Equal(HotkeyGesture.Default, settings.HotkeyGesture);
        Assert.False(settings.StartWithWindows);
        Assert.Equal(ThemeMode.Dark, settings.Theme);
        Assert.Contains("node_modules", settings.ExcludedNames);
    }

    [Fact]
    public void CorruptSettingsGiveDefaultsAndAreKeptAside()
    {
        using var tree = new TempTree();
        var file = tree.Path("settings.json");
        File.WriteAllText(file, "{ not json");

        var settings = SettingsStore.Load(file);

        Assert.Equal(HotkeyGesture.Default, settings.HotkeyGesture);
        Assert.True(File.Exists(tree.Path("settings.corrupt.json")));
    }

    [Fact]
    public void InvalidHotkeyTextFallsBackToDefault()
    {
        Assert.Equal(HotkeyGesture.Default, new AppSettings { Hotkey = "nonsense" }.HotkeyGesture);
    }
}
