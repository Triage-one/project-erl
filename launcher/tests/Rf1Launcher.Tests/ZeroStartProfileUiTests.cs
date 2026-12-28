using System.Xml.Linq;
using Rf1Launcher.Core.Profiles;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class ZeroStartProfileUiTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"rf1_zerostart_ui_{Guid.NewGuid():N}");

    public ZeroStartProfileUiTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    private static string FindLauncherRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Rf1Launcher.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate launcher/Rf1Launcher.sln from test output directory.");
    }

    [Fact]
    public void ZeroStart_MissingGameDirOrEmptyUserData_ListsZeroProfilesWithoutThrowing()
    {
        var service = new DriverProfileService();

        // 1. Non-existent game directory
        var missingDir = Path.Combine(_tempRoot, "does_not_exist");
        Assert.Empty(service.ListProfiles(missingDir));

        // 2. Existing game directory with NO UserData folder yet
        var freshGameDir = Path.Combine(_tempRoot, "fresh_game");
        Directory.CreateDirectory(freshGameDir);
        Assert.Empty(service.ListProfiles(freshGameDir));

        // 3. Existing game directory with empty UserData folder
        Directory.CreateDirectory(Path.Combine(freshGameDir, "UserData"));
        Assert.Empty(service.ListProfiles(freshGameDir));
    }

    [Fact]
    public void ZeroStart_CreateProfileFromEmptyGameDir_AppearsImmediatelyOnRefresh()
    {
        var service = new DriverProfileService();
        var freshGameDir = Path.Combine(_tempRoot, "fresh_game_create");
        Directory.CreateDirectory(freshGameDir);

        // Before creation: 0 profiles
        Assert.Empty(service.ListProfiles(freshGameDir));

        // Create profile from zero (no UserData directory existed yet)
        var created = service.CreateProfile(freshGameDir, "ZeroStartDriver", DriverProfilePreset.AlperenKisiDefaults);
        Assert.Equal("ZeroStartDriver", created.ProfileName);
        Assert.NotEmpty(created.WrittenFiles);
        Assert.True(File.Exists(Path.Combine(freshGameDir, "UserData", "ZeroStartDriver", "ZeroStartDriver.plr")));

        // Refreshing profile list immediately discovers the newly created valid profile
        var listed = service.ListProfiles(freshGameDir);
        var valid = listed.Where(p => p.IsValid).ToList();
        Assert.Single(valid);
        Assert.Equal("ZeroStartDriver", valid[0].ProfileName);
    }

    [Fact]
    public void HomeViewXaml_HasAlwaysVisibleEnabledProfileSettingsButton()
    {
        var launcherRoot = FindLauncherRoot();
        var homeViewPath = Path.Combine(launcherRoot, "src", "Rf1Launcher.UI", "Views", "HomeView.xaml");
        Assert.True(File.Exists(homeViewPath), $"Missing {homeViewPath}");

        var doc = XDocument.Load(homeViewPath);
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        var profileSettingsBtn = doc
            .Descendants(wpf + "Button")
            .FirstOrDefault(b => string.Equals(
                (string?)b.Attribute("Command"),
                "{Binding OpenProfileSettingsCommand}",
                StringComparison.Ordinal));

        Assert.NotNull(profileSettingsBtn);

        // Must NOT be hidden behind ShowCreateProfileBanner or HasValidProfile
        Assert.Null(profileSettingsBtn!.Attribute("Visibility"));
        Assert.Null(profileSettingsBtn.Attribute("IsEnabled"));

        // Must have localized tooltip, localized text, and vector icon
        Assert.Contains("Home_ProfileSettingsTooltip", (string?)profileSettingsBtn.Attribute("ToolTip") ?? string.Empty);
        var textBlock = profileSettingsBtn.Descendants(wpf + "TextBlock").FirstOrDefault();
        Assert.NotNull(textBlock);
        Assert.Contains("Home_ProfileSettingsBtn", (string?)textBlock!.Attribute("Text") ?? string.Empty);
        Assert.NotEmpty(profileSettingsBtn.Descendants(wpf + "Path"));
    }

    [Fact]
    public void NavigationAndRefreshWiring_RoutesZeroStartProfileSettingsAndRefreshesHomeOnReturn()
    {
        var launcherRoot = FindLauncherRoot();
        var uiRoot = Path.Combine(launcherRoot, "src", "Rf1Launcher.UI");

        var contextSrc = File.ReadAllText(Path.Combine(uiRoot, "Services", "LauncherContext.cs"));
        var homeVmSrc = File.ReadAllText(Path.Combine(uiRoot, "ViewModels", "HomeViewModel.cs"));
        var mainVmSrc = File.ReadAllText(Path.Combine(uiRoot, "ViewModels", "MainViewModel.cs"));
        var settingsVmSrc = File.ReadAllText(Path.Combine(uiRoot, "ViewModels", "SettingsViewModel.cs"));

        // LauncherContext exposes RequestOpenProfileSettings -> ProfileSettingsCategoryIndex (4)
        Assert.Contains("public const int ProfileSettingsCategoryIndex = 4;", contextSrc);
        Assert.Contains("public void RequestOpenProfileSettings()", contextSrc);

        // HomeViewModel exposes OpenProfileSettingsCommand (no CanExecute restriction) and public RefreshDriverProfiles
        Assert.Contains("private void OpenProfileSettings()", homeVmSrc);
        Assert.Contains("_context.RequestOpenProfileSettings();", homeVmSrc);
        Assert.Contains("public void RefreshDriverProfiles()", homeVmSrc);

        // MainViewModel routes SettingsCategoryRequested -> Settings tab + Profile category and refreshes Home on return to tab 0
        Assert.Contains("Context.SettingsCategoryRequested +=", mainVmSrc);
        Assert.Contains("Settings.SelectedCategoryIndex = categoryIndex;", mainVmSrc);
        Assert.Contains("Home.RefreshDriverProfiles();", mainVmSrc);

        // SettingsViewModel refreshes profiles when category switches to ProfileSettingsCategoryIndex
        Assert.Contains("partial void OnSelectedCategoryIndexChanged(int value)", settingsVmSrc);
        Assert.Contains("LauncherContext.ProfileSettingsCategoryIndex", settingsVmSrc);
    }

    [Fact]
    public void LocalizationService_DefinesProfileSettingsKeysInBothTurkishAndEnglish()
    {
        var launcherRoot = FindLauncherRoot();
        var locPath = Path.Combine(launcherRoot, "src", "Rf1Launcher.UI", "Services", "LocalizationService.cs");
        var src = File.ReadAllText(locPath);

        string[] requiredKeys =
        [
            "Home_ProfileSettingsBtn",
            "Home_ProfileSettingsTooltip",
            "Home_ProfileGameDirNotSet",
            "Home_ProfileEmptyStatus"
        ];

        var englishStart = src.IndexOf("private static readonly Dictionary<string, string> English", StringComparison.Ordinal);
        Assert.True(englishStart > 0, "Could not locate English dictionary in LocalizationService.cs");

        var turkishSection = src[..englishStart];
        var englishSection = src[englishStart..];

        foreach (var key in requiredKeys)
        {
            Assert.Contains($"[\"{key}\"]", turkishSection);
            Assert.Contains($"[\"{key}\"]", englishSection);
        }
    }

    [Fact]
    public void ReleaseViews_ContainNoLeftoverUpdateTestOrDebugControls()
    {
        var launcherRoot = FindLauncherRoot();
        var uiRoot = Path.Combine(launcherRoot, "src", "Rf1Launcher.UI");
        string[] viewPaths =
        [
            Path.Combine(uiRoot, "MainWindow.xaml"),
            Path.Combine(uiRoot, "Views", "HomeView.xaml"),
            Path.Combine(uiRoot, "Views", "SettingsView.xaml"),
            Path.Combine(uiRoot, "Views", "UpdatesView.xaml")
        ];

        string[] forbiddenTokens =
        [
            "Update Test",
            "Test Update",
            "Trial Update",
            "DebugUpdate",
            "SimulateUpdate"
        ];

        foreach (var path in viewPaths)
        {
            Assert.True(File.Exists(path), $"Missing view {path}");
            var content = File.ReadAllText(path);
            foreach (var token in forbiddenTokens)
            {
                Assert.DoesNotContain(token, content, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
