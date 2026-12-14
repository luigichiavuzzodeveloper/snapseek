using Microsoft.Win32;
using Snapseek.App.Services;
using Snapseek.App.ViewModels;
using Snapseek.Core.Settings;

namespace Snapseek.Tests;

public class SettingsViewModelTests
{
    private static readonly HotkeyGesture Taken = HotkeyGesture.Default;
    private static readonly HotkeyGesture Free = HotkeyGesture.Alternatives[0];

    private static SettingsViewModel Create(AppSettings? settings = null) =>
        new(settings ?? new AppSettings(), startWithWindows: false, isAvailable: g => g != Taken, suggest: () => Free);

    [Fact]
    public void TakenShortcutIsInvalidAndSuggestsAnAlternative()
    {
        var vm = Create();

        Assert.False(vm.HotkeyValid);
        Assert.True(vm.HasSuggestion);
        Assert.Contains(Free.ToString(), vm.SuggestionText);

        vm.UseSuggestion();

        Assert.True(vm.HotkeyValid);
        Assert.Equal(Free, vm.Hotkey);
        Assert.False(vm.HasSuggestion);
    }

    [Fact]
    public void ShortcutWithoutModifierIsInvalid()
    {
        var vm = Create();

        vm.SetHotkey(new HotkeyGesture(HotkeyModifiers.None, 0x41));

        Assert.False(vm.HotkeyValid);
        Assert.False(vm.HasSuggestion);
    }

    [Fact]
    public void BuildSettingsReflectsEditsAndKeepsOtherFields()
    {
        var original = new AppSettings { RescanIntervalMinutes = 45 };
        var vm = Create(original);
        vm.SetHotkey(Free);
        vm.StartWithWindows = true;
        vm.IsLight = true;
        vm.IncludeHidden = true;
        Assert.True(vm.AddPath(@"D:\Archive\"));
        Assert.False(vm.AddPath(@"d:\archive"));
        vm.NewName = "dist";
        Assert.True(vm.AddName());
        vm.NewName = "bad|name";
        Assert.False(vm.AddName());

        var built = vm.BuildSettings();

        Assert.Equal(Free.ToString(), built.Hotkey);
        Assert.True(built.StartWithWindows);
        Assert.Equal(ThemeMode.Light, built.Theme);
        Assert.True(built.IncludeHidden);
        Assert.Contains(@"D:\Archive", built.ExcludedPaths);
        Assert.Contains("dist", built.ExcludedNames);
        Assert.Equal(45, built.RescanIntervalMinutes);
        Assert.False(vm.IsDark);
    }

    [Fact]
    public void ResetRestoresDefaultExclusions()
    {
        var vm = Create(new AppSettings { ExcludedNames = new() { "x" }, ExcludedPaths = new(), IncludeSystem = true });

        vm.ResetIndexDefaults();

        Assert.Contains("node_modules", vm.ExcludedNames);
        Assert.DoesNotContain("x", vm.ExcludedNames);
        Assert.Contains("%SystemRoot%", vm.ExcludedPaths);
        Assert.False(vm.IncludeSystem);
    }

    [Fact]
    public void StartupRegistrationWritesAndRemovesTheRunValue()
    {
        var keyPath = $@"Software\Snapseek.Tests\{Guid.NewGuid():N}";
        var registration = new StartupRegistration(keyPath);
        const string exe = @"C:\Apps\Snapseek\Snapseek.exe";
        try
        {
            Assert.False(registration.IsEnabled(exe));

            registration.Set(true, exe);

            Assert.True(registration.IsEnabled(exe));
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                Assert.Equal("\"C:\\Apps\\Snapseek\\Snapseek.exe\" --background", key!.GetValue("Snapseek"));
            }

            Assert.False(registration.IsEnabled(@"D:\Other\Snapseek.exe"));
            registration.Set(false, exe);
            Assert.False(registration.IsEnabled(exe));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Snapseek.Tests", throwOnMissingSubKey: false);
        }
    }
}
