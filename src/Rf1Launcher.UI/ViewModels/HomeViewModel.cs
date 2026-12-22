using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rf1Launcher.Core.Auditing;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Pe;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private bool _syncingOptions;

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
    private string _activeProfileText = "Player";

    [ObservableProperty]
    private bool _showCreateProfileBanner;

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

    public HomeViewModel(LauncherContext context)
    {
        _context = context;
        _modId = _loc["Home_NotLoaded"];
        _manifestStatusText = _loc["Home_NoManifestVerified"];
        _vaultStatusText = _loc["Common_NotChecked"];
        _laaStatusText = _loc["Common_Unknown"];
        _laaFlagDisplayText = _loc["Common_Disabled"];
        _replayCountText = _loc["Home_ReplaysZero"];
        _latestAuditSummary = _loc["Home_NoAuditLogs"];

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
                RefreshCommand.NotifyCanExecuteChanged();
                ConfigureHudCommand.NotifyCanExecuteChanged();
            }
        };

        _loc.LanguageChanged += async (_, _) =>
        {
            try
            {
                await RefreshAsync();
            }
            catch
            {
                // Non-fatal UI refresh error
            }
        };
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
        var hasValidProfile = Directory.Exists(gameDir)
            && _context.ConfigManager.HasValidProfile(gameDir, _context.Settings.DriverProfile);
        ShowCreateProfileBanner = Directory.Exists(gameDir) && !hasValidProfile;
        ActiveProfileText = hasValidProfile
            ? _context.Settings.DriverProfile
            : _loc.Format("Home_ProfileNotCreatedYet", _context.Settings.DriverProfile);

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
    private void OpenProfileCreator()
    {
        _context.RequestNavigateToTab(4);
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
}
