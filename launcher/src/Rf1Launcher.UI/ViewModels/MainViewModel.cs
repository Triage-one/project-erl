using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public LauncherContext Context { get; }
    public LocalizationService Loc { get; } = LocalizationService.Instance;

    public HomeViewModel Home { get; }
    public MultiplayerViewModel Multiplayer { get; }
    public DedicatedServerViewModel DedicatedServer { get; }
    public IntegrityViewModel Integrity { get; }
    public SettingsViewModel Settings { get; }
    public UpdaterViewModel Updates { get; }
    public AdminViewModel Admin { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuickConnect))]
    private int _selectedTabIndex;

    public bool ShowQuickConnect => SelectedTabIndex == 1;

    [ObservableProperty]
    private string _quickConnectAddress;

    [ObservableProperty]
    private VerificationBadgeState _badgeState;

    [ObservableProperty]
    private string _statusMessage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isAdminMode;

    public ObservableCollection<string> QuickConnectHistory { get; } = new();

    public string LauncherVersion { get; } = ResolveLauncherVersion();

    private static string ResolveLauncherVersion()
    {
        var asm = typeof(MainViewModel).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIdx = info.IndexOf('+');
            var clean = plusIdx > 0 ? info[..plusIdx] : info;
            return clean.StartsWith('v') || clean.StartsWith('V') ? clean : $"v{clean}";
        }

        var ver = asm.GetName().Version;
        return ver is not null ? $"v{ver.Major}.{ver.Minor}.{ver.Build}" : "v4.1.2";
    }

    public bool IsTurkish => Loc.IsTurkish;
    public bool IsEnglish => Loc.IsEnglish;

    public string BadgeText => BadgeState switch
    {
        VerificationBadgeState.Verified => Loc["Badge_Verified"],
        VerificationBadgeState.Locked => Loc["Badge_Locked"],
        VerificationBadgeState.Mismatch => Loc["Badge_Mismatch"],
        _ => Loc["Badge_Unknown"]
    };

    public MainViewModel(LauncherContext context)
    {
        Context = context;
        _quickConnectAddress = context.Settings.LastQuickConnect;
        _badgeState = context.BadgeState;
        _statusMessage = context.StatusMessage;
        _isBusy = context.IsBusy;
        _isAdminMode = context.Settings.IsAdminMode;

        foreach (var item in context.Settings.QuickConnectHistory.Take(5))
        {
            if (!string.IsNullOrWhiteSpace(item))
            {
                QuickConnectHistory.Add(item);
            }
        }

        Updates = new UpdaterViewModel(context);
        Home = new HomeViewModel(context, Updates);
        Multiplayer = new MultiplayerViewModel(context);
        DedicatedServer = new DedicatedServerViewModel(context);
        Integrity = new IntegrityViewModel(context);
        Settings = new SettingsViewModel(context);
        Settings.SetSettingsTabActive(SelectedTabIndex == LauncherContext.SettingsTabIndex);
        Admin = new AdminViewModel(context);

        Updates.NavigateToUpdatesRequested += (_, _) => SelectedTabIndex = 5;
        Updates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(UpdaterViewModel.IsWorking)
                or nameof(UpdaterViewModel.IsLauncherUpdateAvailable)
                or nameof(UpdaterViewModel.IsModUpdateAvailable)
                or nameof(UpdaterViewModel.LauncherStatusBadgeText)
                or nameof(UpdaterViewModel.ModStatusBadgeText))
            {
                SyncUpdaterGateToContext();
            }
        };
        Context.NavigationRequested += (_, tabIndex) => SelectedTabIndex = tabIndex;
        Context.SettingsCategoryRequested += (_, categoryIndex) =>
        {
            SelectedTabIndex = LauncherContext.SettingsTabIndex;
            Settings.SelectedCategoryIndex = categoryIndex;
            if (categoryIndex == LauncherContext.ProfileSettingsCategoryIndex)
            {
                Settings.RefreshProfiles();
            }
        };

        Context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.BadgeState))
            {
                BadgeState = Context.BadgeState;
            }
            else if (e.PropertyName == nameof(LauncherContext.StatusMessage))
            {
                StatusMessage = Context.StatusMessage;
            }
            else if (e.PropertyName is nameof(LauncherContext.IsBusy) or nameof(LauncherContext.CanUseOnlineFeatures))
            {
                IsBusy = Context.IsBusy;
                QuickJoinCommand.NotifyCanExecuteChanged();
            }
        };

        Loc.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsTurkish));
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(BadgeText));
            Context.RefreshGateLocalizedText();
        };
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        Settings.SetSettingsTabActive(value == LauncherContext.SettingsTabIndex);

        if (value == 0)
        {
            Home.RefreshDriverProfiles();
        }
        else if (value == 1 && Multiplayer.ScanLanServersCommand.CanExecute(null))
        {
            _ = Multiplayer.ScanLanServersCommand.ExecuteAsync(null);
        }
        else if (value == LauncherContext.SettingsTabIndex &&
                 Settings.SelectedCategoryIndex == LauncherContext.ProfileSettingsCategoryIndex)
        {
            Settings.RefreshProfiles();
        }
    }

    partial void OnBadgeStateChanged(VerificationBadgeState value)
    {
        OnPropertyChanged(nameof(BadgeText));
    }

    public async Task InitializeAsync()
    {
        // Self-heal missing Plugins/RFE/Config/rfeweather.ini (UDP 1975 for F1CSpray + RFE physics)
        try { Rf1Launcher.Core.Dedicated.RfactorConfigManager.EnsureRfeWeatherConfig(Context.Settings.GameDir); } catch { }

        await Home.RefreshAsync();
        await Multiplayer.LoadFavoritesAsync();
        DedicatedServer.RefreshDiscovery();
        Settings.RefreshProfiles();
        await Integrity.RefreshDisplayAsync();
        await Admin.InspectGameExeAsync();
        CheckFirstRunSetupPrompt();

        // Automatically run GitHub update check + local integrity verification at startup
        // so hosting/joining unlocks automatically once both pass.
        if (Updates.CheckAllUpdatesCommand.CanExecute(null))
        {
            _ = Updates.CheckAllUpdatesCommand.ExecuteAsync(null);
        }

        _ = Context.RunVerificationAsync(acquireLocks: false);
    }

    private void SyncUpdaterGateToContext()
    {
        var upToDateLabel = Updates.Strings["Upd_StatusUpToDate"];
        var notCheckedLabel = Updates.Strings["Upd_StatusNotChecked"];
        var checkingLabel = Updates.Strings["Upd_StatusChecking"];

        var hasUpdate = Updates.IsLauncherUpdateAvailable || Updates.IsModUpdateAvailable;
        var completed = !Updates.IsWorking &&
                        !string.Equals(Updates.LauncherStatusBadgeText, notCheckedLabel, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(Updates.LauncherStatusBadgeText, checkingLabel, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(Updates.ModStatusBadgeText, notCheckedLabel, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(Updates.ModStatusBadgeText, checkingLabel, StringComparison.OrdinalIgnoreCase);

        var isUpToDate = completed &&
                         !hasUpdate &&
                         string.Equals(Updates.LauncherStatusBadgeText, upToDateLabel, StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(Updates.ModStatusBadgeText, upToDateLabel, StringComparison.OrdinalIgnoreCase);

        Context.UpdateGitHubGateState(completed, isUpToDate, hasUpdate);
    }

    private void CheckFirstRunSetupPrompt()
    {
        var gameDir = Context.Settings.GameDir;
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            return;
        }

        var userDataDir = Path.Combine(gameDir, "UserData");
        var hasProfiles = Directory.Exists(userDataDir) && Directory.EnumerateDirectories(userDataDir).Any();
        var needsBenchmarks = false;
        var configIniPath = Path.Combine(gameDir, "Config.ini");
        if (File.Exists(configIniPath))
        {
            try
            {
                needsBenchmarks = File.ReadLines(configIniPath)
                    .Any(l => l.Trim().Equals("RunBenchmarks=1", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                // Ignore read errors
            }
        }

        if (!hasProfiles || needsBenchmarks)
        {
            Context.StatusMessage = Loc["Status_FirstRunSetupPrompt"];
        }
    }

    [RelayCommand]
    private void SelectTab(string? indexStr)
    {
        if (int.TryParse(indexStr, out var idx))
        {
            SelectedTabIndex = idx;
        }
    }

    [RelayCommand]
    private async Task SelectLanguageAsync(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return;
        }

        await Context.SetUiLanguageAsync(language);
    }

    private bool CanQuickJoin() => !IsBusy && Context.CanUseOnlineFeatures;

    [RelayCommand(CanExecute = nameof(CanQuickJoin))]
    private async Task QuickJoinAsync()
    {
        var endpoint = QuickConnectAddress.Trim();
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            Context.StatusMessage = Loc["Status_EnterQuickConnect"];
            return;
        }

        if (endpoint.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '\0'))
        {
            Context.StatusMessage = Loc.Format("Status_InvalidEndpoint", endpoint);
            return;
        }

        if (!endpoint.Contains(':'))
        {
            // rFactor 1 +connect expects the UDP Query Port (default 34297), not the Simulation Port (34397).
            endpoint += ":34297";
        }
        else
        {
            var lastColon = endpoint.LastIndexOf(':');
            var hostPart = endpoint[..lastColon];
            var portPart = endpoint[(lastColon + 1)..];
            if (string.IsNullOrWhiteSpace(hostPart) || !int.TryParse(portPart, out var parsedPort) || parsedPort is < 1 or > 65535)
            {
                Context.StatusMessage = Loc.Format("Status_InvalidEndpoint", endpoint);
                return;
            }
        }

        Context.Settings.LastQuickConnect = endpoint;
        UpdateQuickConnectHistory(endpoint);
        try
        {
            await Context.SaveSettingsAsync();
        }
        catch (Exception ex)
        {
            Context.StatusMessage = ex.Message;
        }

        var hostOnly = endpoint.Contains(':') ? endpoint[..endpoint.LastIndexOf(':')] : endpoint;
        var companionUrl = Context.Settings.UseCompanionAntiBypass
            ? (!string.IsNullOrWhiteSpace(Context.Settings.CompanionUrl) &&
               !string.Equals(Context.Settings.CompanionUrl.Trim(), "http://127.0.0.1:5099", StringComparison.OrdinalIgnoreCase)
                ? Context.Settings.CompanionUrl.Trim()
                : $"http://{hostOnly}:5099")
            : null;

        await Context.LaunchGameAsync(connectEndpoint: endpoint, companionUrl: companionUrl);
        await Home.RefreshAsync();
    }

    private void UpdateQuickConnectHistory(string endpoint)
    {
        var existingIdx = -1;
        for (var i = 0; i < QuickConnectHistory.Count; i++)
        {
            if (string.Equals(QuickConnectHistory[i], endpoint, StringComparison.OrdinalIgnoreCase))
            {
                existingIdx = i;
                break;
            }
        }

        if (existingIdx == 0)
        {
            return;
        }

        if (existingIdx > 0)
        {
            QuickConnectHistory.RemoveAt(existingIdx);
        }

        QuickConnectHistory.Insert(0, endpoint);
        while (QuickConnectHistory.Count > 5)
        {
            QuickConnectHistory.RemoveAt(QuickConnectHistory.Count - 1);
        }

        Context.Settings.QuickConnectHistory = QuickConnectHistory.ToList();
    }
}
