using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rf1Launcher.Core.Auditing;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Pe;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class HomeViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly UpdaterViewModel? _updater;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private bool _syncingOptions;
    private FileSystemWatcher? _profileWatcher;
    private string? _watchedUserDataDir;
    private int _profileRefreshQueued;

    [ObservableProperty]
    private string _modId = string.Empty;

    [ObservableProperty]
    private string _signerKeyId = "-";

    [ObservableProperty]
    private string _manifestSha256 = "-";

    [ObservableProperty]
    private int _trackedFileCount;

    [ObservableProperty]
    private string _manifestStatusText = string.Empty;

    [ObservableProperty]
    private string _vaultStatusText = string.Empty;

    [ObservableProperty]
    private bool _vaultValid;

    [ObservableProperty]
    private string _laaStatusText = string.Empty;

    [ObservableProperty]
    private bool _isLargeAddressAware;

    [ObservableProperty]
    private string _laaFlagDisplayText = string.Empty;

    [ObservableProperty]
    private string _replayCountText = string.Empty;

    [ObservableProperty]
    private string _latestAuditSummary = string.Empty;

    [ObservableProperty]
    private string _activeProfileText = string.Empty;

    [ObservableProperty]
    private bool _hasValidProfile;

    [ObservableProperty]
    private string? _selectedProfile = string.Empty;

    public ObservableCollection<string> AvailableProfiles { get; } = new();

    [ObservableProperty]
    private bool _showCreateProfileBanner;

    // Home GitHub Update Status Summary
    [ObservableProperty] private string _homeUpdateBadgeText = string.Empty;
    [ObservableProperty] private Brush _homeUpdateBadgeBrush = new SolidColorBrush(Color.FromRgb(0x7D, 0x85, 0x90));
    [ObservableProperty] private string _homeUpdateSummaryText = string.Empty;
    [ObservableProperty] private string _homeUpdateButtonText = string.Empty;
    [ObservableProperty] private bool _hasAnyUpdateAvailable;

    // In-Game HUD & Turkish Game Translation toggles
    [ObservableProperty]
    private bool _useTurkishGameTranslation;

    [ObservableProperty]
    private bool _turkishDictionaryPresent;

    [ObservableProperty]
    private string _turkishDictionaryStatusText = string.Empty;

    [ObservableProperty]
    private bool _enableInGameHud;

    [ObservableProperty]
    private bool _hudAvailable;

    [ObservableProperty]
    private bool _hudPluginsInstalled;

    [ObservableProperty]
    private string _hudBundleStatusText = string.Empty;

    [ObservableProperty]
    private string _hudPluginsStatusText = string.Empty;

    public HomeViewModel(LauncherContext context, UpdaterViewModel? updater = null)
    {
        _context = context;
        _updater = updater;
        _modId = _loc["Home_NotLoaded"];
        _manifestStatusText = _loc["Home_NoManifestVerified"];
        _vaultStatusText = _loc["Common_NotChecked"];
        _laaStatusText = _loc["Common_Unknown"];
        _laaFlagDisplayText = _loc["Common_Disabled"];
        _replayCountText = _loc["Home_ReplaysZero"];
        _latestAuditSummary = _loc["Home_NoAuditLogs"];
        _activeProfileText = _loc["Home_ProfileEmptyStatus"];

        SyncOptionsFromSettings();

        _context.SettingsChanged += async (_, _) =>
        {
            try
            {
                SyncOptionsFromSettings();
                await RefreshAsync();
            }
            catch (Exception ex)
            {
                _context.StatusMessage = _loc.Format("Status_RefreshFailed", ex.Message);
            }
        };

        _context.IntegrityUpdated += (_, _) =>
        {
            UpdateFromLastGate();
            LoadLatestAuditSummary();
            if (Directory.Exists(_context.Settings.GameDir))
            {
                try
                {
                    var replays = _context.Auditor.SnapshotReplays(_context.Settings.GameDir);
                    ReplayCountText = _loc.Format("Home_ReplaysCount", replays.Count);
                }
                catch
                {
                    ReplayCountText = _loc["Home_ReplaysZero"];
                }
            }
        };

        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsBusy))
            {
                VerifyNowCommand.NotifyCanExecuteChanged();
                PlaySinglePlayerCommand.NotifyCanExecuteChanged();
                PlayMultiPlayerCommand.NotifyCanExecuteChanged();
                RefreshCommand.NotifyCanExecuteChanged();
                ConfigureHudCommand.NotifyCanExecuteChanged();
            }
            else if (e.PropertyName == nameof(LauncherContext.IsGameRunning))
            {
                try
                {
                    if (_profileWatcher is not null)
                    {
                        _profileWatcher.EnableRaisingEvents = !_context.IsGameRunning;
                    }
                }
                catch
                {
                    // Non-fatal
                }
            }
        };

        _loc.LanguageChanged += async (_, _) =>
        {
            try
            {
                await RefreshAsync();
                SyncUpdateSummaryFromUpdater();
            }
            catch
            {
                // Non-fatal UI refresh error
            }
        };

        if (_updater is not null)
        {
            _updater.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(UpdaterViewModel.IsLauncherUpdateAvailable)
                    or nameof(UpdaterViewModel.IsModUpdateAvailable)
                    or nameof(UpdaterViewModel.LauncherStatusBadgeText)
                    or nameof(UpdaterViewModel.ModStatusBadgeText)
                    or nameof(UpdaterViewModel.LauncherStatusBrush)
                    or nameof(UpdaterViewModel.ModStatusBrush)
                    or nameof(UpdaterViewModel.LauncherStatusMessage)
                    or nameof(UpdaterViewModel.ModStatusMessage)
                    or nameof(UpdaterViewModel.LauncherLatestTag)
                    or nameof(UpdaterViewModel.ModLatestTag)
                    or nameof(UpdaterViewModel.IsWorking))
                {
                    SyncUpdateSummaryFromUpdater();
                }
            };
        }

        SyncUpdateSummaryFromUpdater();
    }

    private void SyncUpdateSummaryFromUpdater()
    {
        if (_updater is null)
        {
            HasAnyUpdateAvailable = false;
            HomeUpdateBadgeText = _loc["Common_NotChecked"];
            HomeUpdateSummaryText = string.Empty;
            HomeUpdateButtonText = _loc["Home_UpdateBtnGo"];
            return;
        }

        HasAnyUpdateAvailable = _updater.IsLauncherUpdateAvailable || _updater.IsModUpdateAvailable;
        HomeUpdateButtonText = HasAnyUpdateAvailable
            ? _loc["Home_UpdateBtnUpdateNow"]
            : _loc["Home_UpdateBtnGo"];

        if (_updater.IsWorking)
        {
            HomeUpdateBadgeText = _updater.Strings["Upd_StatusChecking"];
            HomeUpdateBadgeBrush = _updater.ModStatusBrush;
            HomeUpdateSummaryText = _updater.ProgressMessage;
            return;
        }

        if (HasAnyUpdateAvailable)
        {
            HomeUpdateBadgeText = _updater.Strings["Upd_StatusAvailable"];
            HomeUpdateBadgeBrush = _updater.IsLauncherUpdateAvailable
                ? _updater.LauncherStatusBrush
                : _updater.ModStatusBrush;
            var targetTag = _updater.IsLauncherUpdateAvailable && !string.IsNullOrWhiteSpace(_updater.LauncherLatestTag) && _updater.LauncherLatestTag != "-"
                ? _updater.LauncherLatestTag
                : _updater.ModLatestTag;
            HomeUpdateSummaryText = _loc.Format("Home_UpdateAvailableSummary", targetTag);
            return;
        }

        HomeUpdateBadgeText = string.IsNullOrWhiteSpace(_updater.ModStatusBadgeText)
            ? _updater.LauncherStatusBadgeText
            : _updater.ModStatusBadgeText;
        HomeUpdateBadgeBrush = _updater.ModStatusBrush;

        if (string.Equals(HomeUpdateBadgeText, _updater.Strings["Upd_StatusUpToDate"], StringComparison.OrdinalIgnoreCase))
        {
            HomeUpdateSummaryText = _loc.Format("Home_UpdateAllUpToDate", _updater.LauncherLocalVersion);
        }
        else
        {
            HomeUpdateSummaryText = !string.IsNullOrWhiteSpace(_updater.ModStatusMessage)
                ? _updater.ModStatusMessage
                : _updater.LauncherStatusMessage;
        }
    }

    private void SyncOptionsFromSettings()
    {
        _syncingOptions = true;
        try
        {
            UseTurkishGameTranslation = _context.Settings.UseTurkishGameTranslation;
            EnableInGameHud = _context.Settings.EnableInGameHud;
        }
        finally
        {
            _syncingOptions = false;
        }
    }

    partial void OnUseTurkishGameTranslationChanged(bool value)
    {
        if (_syncingOptions)
        {
            return;
        }

        _context.Settings.UseTurkishGameTranslation = value;
        _ = SaveQuickOptionAsync();
    }

    partial void OnEnableInGameHudChanged(bool value)
    {
        if (_syncingOptions)
        {
            return;
        }

        _context.Settings.EnableInGameHud = value;
        _ = SaveQuickOptionAsync();
    }

    partial void OnSelectedProfileChanged(string? value)
    {
        if (_syncingOptions || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!string.Equals(_context.Settings.DriverProfile, value, StringComparison.OrdinalIgnoreCase))
        {
            _context.Settings.DriverProfile = value;
            ActiveProfileText = value;
            _ = SaveQuickOptionAsync();
        }
    }

    private void EnsureProfileWatcher(string gameDir)
    {
        var userDataDir = string.IsNullOrWhiteSpace(gameDir)
            ? string.Empty
            : Path.Combine(gameDir, "UserData");

        if (string.Equals(_watchedUserDataDir, userDataDir, StringComparison.OrdinalIgnoreCase) && _profileWatcher is not null)
        {
            return;
        }

        _profileWatcher?.Dispose();
        _profileWatcher = null;
        _watchedUserDataDir = null;

        if (string.IsNullOrWhiteSpace(userDataDir) || !Directory.Exists(userDataDir))
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(userDataDir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite,
                EnableRaisingEvents = !_context.IsGameRunning
            };
            watcher.Created += OnUserDataChanged;
            watcher.Renamed += OnUserDataChanged;
            watcher.Deleted += OnUserDataChanged;
            _profileWatcher = watcher;
            _watchedUserDataDir = userDataDir;
        }
        catch
        {
            // Non-fatal: fallback to post-launch and manual refresh
        }
    }

    private void OnUserDataChanged(object sender, FileSystemEventArgs e)
    {
        if (_context.IsGameRunning)
        {
            return;
        }

        if (Interlocked.Exchange(ref _profileRefreshQueued, 1) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500);
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is not null && !dispatcher.HasShutdownStarted)
                {
                    await dispatcher.InvokeAsync(RefreshDriverProfiles);
                }
            }
            catch
            {
                // Ignore watcher refresh errors
            }
            finally
            {
                Interlocked.Exchange(ref _profileRefreshQueued, 0);
            }
        });
    }

    public void RefreshDriverProfiles()
    {
        var gameDir = _context.Settings.GameDir ?? string.Empty;
        var gameDirExists = !string.IsNullOrWhiteSpace(gameDir) && Directory.Exists(gameDir);
        EnsureProfileWatcher(gameDir);

        List<string> profiles;
        if (gameDirExists)
        {
            try
            {
                profiles = _context.ProfileService.ListProfiles(gameDir)
                    .Where(p => p.IsValid)
                    .OrderByDescending(p => p.LastModifiedUtc)
                    .Select(p => p.ProfileName)
                    .ToList();
            }
            catch
            {
                profiles = new List<string>();
            }
        }
        else
        {
            profiles = new List<string>();
        }

        var currentDriverProfile = _context.Settings.DriverProfile ?? string.Empty;
        if (profiles.Count > 0 && !profiles.Any(p => string.Equals(p, currentDriverProfile, StringComparison.OrdinalIgnoreCase)))
        {
            _context.Settings.DriverProfile = profiles[0];
            currentDriverProfile = profiles[0];
            _ = LauncherSettingsStore.SaveAsync(_context.Settings);
        }

        var hasValid = profiles.Count > 0
            && profiles.Any(p => string.Equals(p, currentDriverProfile, StringComparison.OrdinalIgnoreCase));

        _syncingOptions = true;
        try
        {
            AvailableProfiles.Clear();
            foreach (var p in profiles)
            {
                AvailableProfiles.Add(p);
            }

            HasValidProfile = hasValid;
            ShowCreateProfileBanner = !hasValid;
            SelectedProfile = hasValid ? currentDriverProfile : string.Empty;
            ActiveProfileText = hasValid
                ? currentDriverProfile
                : (gameDirExists ? _loc["Home_ProfileEmptyStatus"] : _loc["Home_ProfileGameDirNotSet"]);
        }
        finally
        {
            _syncingOptions = false;
        }
    }

    public void Dispose()
    {
        _profileWatcher?.Dispose();
        _profileWatcher = null;
    }

    private async Task SaveQuickOptionAsync()
    {
        try
        {
            await _context.SaveSettingsAsync();
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Status_RefreshFailed", ex.Message);
        }
    }

    private bool CanRunWhenNotBusy() => !_context.IsBusy;
    private bool CanConfigureHud() => HudAvailable && !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanRunWhenNotBusy))]
    public async Task RefreshAsync()
    {
        var gameDir = _context.Settings.GameDir;
        var vaultDir = _context.Settings.VaultDir;
        RefreshDriverProfiles();

        // 1. Manifest quick check
        if (Directory.Exists(gameDir))
        {
            try
            {
                var manifestPath = Path.Combine(gameDir, "manifest.json");
                var sigPath = Path.Combine(gameDir, "manifest.sig");
                if (File.Exists(manifestPath) && File.Exists(sigPath))
                {
                    var verify = await ManifestVerifier.VerifyFilesAsync(
                        manifestPath,
                        sigPath,
                        LauncherTrustStore.GetPinnedPublicKeyBytes());

                    if (verify.IsValid && verify.Manifest is not null)
                    {
                        ModId = verify.Manifest.ModId;
                        SignerKeyId = verify.Manifest.SignerKeyId;
                        ManifestSha256 = verify.ManifestSha256 ?? "-";
                        TrackedFileCount = verify.Manifest.Entries.Count;
                        ManifestStatusText = _loc["Home_SignatureValid"];
                    }
                    else
                    {
                        ModId = _loc["Home_InvalidSignature"];
                        SignerKeyId = "-";
                        ManifestSha256 = verify.ManifestSha256 ?? "-";
                        TrackedFileCount = 0;
                        ManifestStatusText = verify.FailureReason ?? _loc["Home_SignatureInvalidFallback"];
                    }
                }
                else
                {
                    ModId = _loc["Home_MissingManifest"];
                    SignerKeyId = "-";
                    ManifestSha256 = "-";
                    TrackedFileCount = 0;
                    ManifestStatusText = _loc["Home_Unverified"];
                }
            }
            catch (Exception ex)
            {
                ModId = _loc["Home_InvalidSignature"];
                SignerKeyId = "-";
                ManifestSha256 = "-";
                TrackedFileCount = 0;
                ManifestStatusText = ex.Message;
            }

            // 2. PE / 4GB LAA check
            var exePath = Path.Combine(gameDir, "rFactor.exe");
            if (File.Exists(exePath))
            {
                try
                {
                    var pe = await PeHeaderInspector.InspectFileAsync(exePath);
                    IsLargeAddressAware = pe.IsLargeAddressAware;
                    LaaFlagDisplayText = pe.IsLargeAddressAware ? _loc["Common_Enabled"] : _loc["Common_Disabled"];
                    LaaStatusText = pe.IsValidPe
                        ? (pe.IsLargeAddressAware ? _loc["Home_LaaEnabled"] : _loc["Home_LaaStandard"])
                        : _loc["Home_InvalidPe"];
                }
                catch (Exception ex)
                {
                    IsLargeAddressAware = false;
                    LaaFlagDisplayText = _loc["Common_Unknown"];
                    LaaStatusText = _loc.Format("Home_ExeInspectFailed", ex.Message);
                }
            }
            else
            {
                IsLargeAddressAware = false;
                LaaFlagDisplayText = _loc["Common_Disabled"];
                LaaStatusText = _loc["Home_ExeNotFound"];
            }

            // 3. Replays snapshot
            try
            {
                var replays = _context.Auditor.SnapshotReplays(gameDir);
                ReplayCountText = _loc.Format("Home_ReplaysCount", replays.Count);
            }
            catch
            {
                ReplayCountText = _loc["Home_ReplaysZero"];
            }
        }
        else
        {
            ModId = _loc["Home_NotLoaded"];
            SignerKeyId = "-";
            ManifestSha256 = "-";
            TrackedFileCount = 0;
            ManifestStatusText = _loc["Home_GameDirNotFound"];
            IsLargeAddressAware = false;
            LaaFlagDisplayText = _loc["Common_Disabled"];
            LaaStatusText = _loc["Home_GameDirNotFound"];
            ReplayCountText = _loc["Home_ReplaysZero"];
        }

        // 4. Vault check
        if (Directory.Exists(vaultDir))
        {
            try
            {
                var vaultInfo = await _context.VaultService.InspectVaultAsync(vaultDir);
                VaultValid = vaultInfo.IsValid;
                VaultStatusText = vaultInfo.IsValid
                    ? _loc.Format("Home_VaultValid", vaultInfo.Metadata?.Binaries.Count ?? 0)
                    : string.Join("; ", vaultInfo.Issues);
            }
            catch (Exception ex)
            {
                VaultValid = false;
                VaultStatusText = _loc.Format("Home_VaultInspectFailed", ex.Message);
            }
        }
        else
        {
            VaultValid = false;
            VaultStatusText = _loc["Home_VaultDirNotFound"];
        }

        // 5. In-Game HUD & Turkish.dic discovery
        RefreshHudAndLanguageStatus();

        // 6. Latest AuditLog summary
        LoadLatestAuditSummary();
        UpdateFromLastGate();
    }

    private void RefreshHudAndLanguageStatus()
    {
        TurkishDictionaryPresent = _context.IsTurkishDictionaryPresent();
        TurkishDictionaryStatusText = TurkishDictionaryPresent
            ? _loc["Home_TurkishDictFound"]
            : _loc["Home_TurkishDictMissing"];

        var hud = _context.DiscoverHud();
        HudAvailable = hud.IsAvailable;
        HudPluginsInstalled = hud.PluginsInstalled;
        HudBundleStatusText = hud.IsAvailable
            ? _loc.Format("Home_HudAvailable", hud.HudDirectory)
            : _loc["Home_HudMissing"];
        HudPluginsStatusText = hud.PluginsInstalled
            ? _loc["Home_HudPluginsOk"]
            : _loc["Home_HudPluginsMissing"];

        ConfigureHudCommand.NotifyCanExecuteChanged();
    }

    private void UpdateFromLastGate()
    {
        var gate = _context.LastGateResult;
        if (gate is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(gate.ManifestSha256))
        {
            ManifestSha256 = gate.ManifestSha256;
        }

        ManifestStatusText = gate.Passed
            ? _loc.Format("Home_GatePassed", gate.VerifiedFileCount)
            : _loc.Format("Home_GateFailed", gate.Violations.Count);
    }

    private void LoadLatestAuditSummary()
    {
        var auditDir = LauncherSettingsStore.AuditLogsDirectory;
        if (!Directory.Exists(auditDir))
        {
            LatestAuditSummary = _loc["Home_NoAuditLogs"];
            return;
        }

        try
        {
            var latest = Directory.EnumerateFiles(auditDir, "session_*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

            if (latest is null)
            {
                LatestAuditSummary = _loc["Home_NoAuditLogs"];
                return;
            }

            try
            {
                var json = File.ReadAllText(latest);
                var record = JsonSerializer.Deserialize<SessionAuditRecord>(
                    json,
                    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                if (record is not null)
                {
                    LatestAuditSummary = _loc.Format(
                        "Home_LatestAuditFormat",
                        record.StartedUtc,
                        record.Mode,
                        record.IntegrityGatePassed ? _loc["Home_AuditPass"] : _loc["Home_AuditFail"],
                        record.Wow64MonitorClean ? _loc["Home_AuditClean"] : _loc["Home_AuditAlert"],
                        record.Replays.Count);
                    return;
                }
            }
            catch
            {
                // Ignore malformed audit file
            }

            LatestAuditSummary = _loc.Format("Home_LatestLogFile", Path.GetFileName(latest));
        }
        catch
        {
            LatestAuditSummary = _loc["Home_NoAuditLogs"];
        }
    }

    [RelayCommand]
    private void OpenProfileSettings()
    {
        _context.RequestOpenProfileSettings();
    }

    [RelayCommand]
    private void OpenProfileCreator()
    {
        _context.RequestOpenProfileSettings();
    }

    [RelayCommand(CanExecute = nameof(CanConfigureHud))]
    private void ConfigureHud()
    {
        try
        {
            _context.LaunchHudConfigurationWindow();
            _context.StatusMessage = _loc["Home_HudConfigLaunched"];
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Home_HudConfigFailed", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunWhenNotBusy))]
    private async Task VerifyNowAsync()
    {
        await _context.RunVerificationAsync(acquireLocks: false);
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRunWhenNotBusy))]
    private async Task PlaySinglePlayerAsync()
    {
        await _context.LaunchGameAsync(connectEndpoint: null, companionUrl: null);
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRunWhenNotBusy))]
    private void PlayMultiPlayer()
    {
        _context.RequestNavigateToTab(1);
    }

    [RelayCommand]
    private void OpenUpdates()
    {
        _context.RequestNavigateToTab(5);
    }

    [RelayCommand]
    private async Task CheckUpdatesNowAsync()
    {
        if (_updater is not null && _updater.CheckAllUpdatesCommand.CanExecute(null))
        {
            await _updater.CheckAllUpdatesCommand.ExecuteAsync(null);
        }
    }
}
