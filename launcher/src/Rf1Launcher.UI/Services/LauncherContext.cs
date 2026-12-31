using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using Rf1Launcher.Core.Auditing;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Hud;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Launching;
using Rf1Launcher.Core.Monitoring;
using Rf1Launcher.Core.Networking;
using Rf1Launcher.Core.Profiles;
using Rf1Launcher.Core.Vault;

namespace Rf1Launcher.UI.Services;

public sealed partial class LauncherContext : ObservableObject, IDisposable
{
    private string _lastSavedGameDir;
    private string _lastSavedVaultDir;

    public LauncherSettings Settings { get; }
    public LocalizationService Loc { get; } = LocalizationService.Instance;
    public HttpClient HttpClient { get; }
    public CompanionClient CompanionClient { get; }
    public IntegrityGateService IntegrityGate { get; }
    public ProtectedVaultService VaultService { get; }
    public GameProcessLauncher ProcessLauncher { get; }
    public RfactorConfigManager ConfigManager { get; }
    public ServerProbeService ProbeService { get; }
    public FavoritesStore FavoritesStore { get; }
    public SessionAuditor Auditor { get; }
    public DedicatedServerSupervisor DedicatedSupervisor { get; }
    public HudOverlaySupervisor HudSupervisor { get; }
    public DriverProfileService ProfileService { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIntegrityVerified))]
    [NotifyPropertyChangedFor(nameof(CanUseOnlineFeatures))]
    [NotifyPropertyChangedFor(nameof(OnlineGateBlockReason))]
    private VerificationBadgeState _badgeState = VerificationBadgeState.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIntegrityVerified))]
    [NotifyPropertyChangedFor(nameof(CanUseOnlineFeatures))]
    [NotifyPropertyChangedFor(nameof(OnlineGateBlockReason))]
    private IntegrityGateResult? _lastGateResult;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseOnlineFeatures))]
    [NotifyPropertyChangedFor(nameof(OnlineGateBlockReason))]
    private bool _isUpdateCheckCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseOnlineFeatures))]
    [NotifyPropertyChangedFor(nameof(OnlineGateBlockReason))]
    private bool _isUpdateUpToDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseOnlineFeatures))]
    [NotifyPropertyChangedFor(nameof(OnlineGateBlockReason))]
    private bool _hasPendingUpdate;

    [ObservableProperty]
    private bool _isGameRunning;

    public bool IsIntegrityVerified =>
        LastGateResult is { Passed: true } &&
        BadgeState is VerificationBadgeState.Verified or VerificationBadgeState.Locked;

    public bool CanUseOnlineFeatures =>
        IsUpdateCheckCompleted && IsUpdateUpToDate && !HasPendingUpdate && IsIntegrityVerified;

    public string OnlineGateBlockReason
    {
        get
        {
            if (CanUseOnlineFeatures)
            {
                return string.Empty;
            }

            if (!IsUpdateCheckCompleted)
            {
                return Loc["Gate_WaitUpdateCheck"];
            }

            if (HasPendingUpdate)
            {
                return Loc["Gate_UpdateRequired"];
            }

            if (!IsUpdateUpToDate)
            {
                return Loc["Gate_UpdateOffline"];
            }

            if (LastGateResult is null)
            {
                return Loc["Gate_WaitIntegrity"];
            }

            return Loc["Gate_IntegrityFailed"];
        }
    }

    public void UpdateGitHubGateState(bool completed, bool isUpToDate, bool hasPendingUpdate)
    {
        IsUpdateCheckCompleted = completed;
        IsUpdateUpToDate = isUpToDate;
        HasPendingUpdate = hasPendingUpdate;
    }

    public void RefreshGateLocalizedText()
    {
        OnPropertyChanged(nameof(OnlineGateBlockReason));
    }

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public event EventHandler? SettingsChanged;
    public event EventHandler? IntegrityUpdated;
    public event EventHandler<int>? NavigationRequested;
    public event EventHandler<int>? SettingsCategoryRequested;

    public const int SettingsTabIndex = 4;
    public const int ProfileSettingsCategoryIndex = 4;

    public void RequestNavigateToTab(int tabIndex) => NavigationRequested?.Invoke(this, tabIndex);
    public void RequestNavigateToSettingsCategory(int categoryIndex) => SettingsCategoryRequested?.Invoke(this, categoryIndex);
    public void RequestOpenProfileSettings() => RequestNavigateToSettingsCategory(ProfileSettingsCategoryIndex);

    public LauncherContext()
    {
        Settings = LauncherSettingsStore.LoadOrCreateDefault();
        Loc.SetLanguage(Settings.UiLanguage);
        _statusMessage = Loc["Status_Ready"];

        _lastSavedGameDir = Settings.GameDir;
        _lastSavedVaultDir = Settings.VaultDir;

        HttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        CompanionClient = new CompanionClient(HttpClient);
        IntegrityGate = new IntegrityGateService();
        VaultService = new ProtectedVaultService();
        Auditor = new SessionAuditor();
        ConfigManager = new RfactorConfigManager();
        ProcessLauncher = new GameProcessLauncher(IntegrityGate, Auditor, ConfigManager);
        ProbeService = new ServerProbeService();
        FavoritesStore = new FavoritesStore();
        DedicatedSupervisor = new DedicatedServerSupervisor(ConfigManager, ProbeService);
        HudSupervisor = new HudOverlaySupervisor();
        ProfileService = new DriverProfileService();

        TryAutoSelectFirstProfile();
        if (!string.IsNullOrWhiteSpace(Settings.GameDir) && Directory.Exists(Settings.GameDir))
        {
            try
            {
                GameProcessLauncher.RestorePendingWindowedModeIfAny(Settings.GameDir, ConfigManager);
            }
            catch
            {
                // Non-fatal on zero-start or restricted directory
            }
        }
    }

    public void TryAutoSelectFirstProfile()
    {
        if (string.IsNullOrWhiteSpace(Settings.GameDir) || !Directory.Exists(Settings.GameDir))
        {
            return;
        }

        try
        {
            var validProfiles = ProfileService.ListProfiles(Settings.GameDir)
                .Where(p => p.IsValid)
                .OrderByDescending(p => p.LastModifiedUtc)
                .Select(p => p.ProfileName)
                .ToList();
            if (validProfiles.Count > 0 &&
                (string.IsNullOrWhiteSpace(Settings.DriverProfile) ||
                 !validProfiles.Contains(Settings.DriverProfile, StringComparer.OrdinalIgnoreCase)))
            {
                Settings.DriverProfile = validProfiles[0];
            }
        }
        catch
        {
            // Non-fatal on zero-start or restricted UserData directory
        }
    }

    public RuntimeIntegrityPolicy BuildRuntimePolicy() => new(
        TerminateOnViolation: Settings.IsAdminMode ? Settings.TerminateOnRuntimeViolation : false,
        EnableSuspiciousProcessScan: Settings.IsAdminMode ? Settings.EnableSuspiciousProcessScan : true);

    public HudDiscoveryResult DiscoverHud(string? gameDirOverride = null, string? hudDirOverride = null)
    {
        var gameDir = gameDirOverride ?? Settings.GameDir;
        var hudDir = hudDirOverride ?? Settings.HudDirectory;

        if (string.IsNullOrWhiteSpace(gameDir))
        {
            return new HudDiscoveryResult(false, null, null, null, false);
        }

        try
        {
            return HudOverlaySupervisor.DiscoverHud(
                gameDir,
                string.IsNullOrWhiteSpace(hudDir) ? null : hudDir);
        }
        catch
        {
            return new HudDiscoveryResult(false, null, null, null, false);
        }
    }

    public bool IsTurkishDictionaryPresent(string? gameDirOverride = null)
    {
        var gameDir = gameDirOverride ?? Settings.GameDir;
        if (string.IsNullOrWhiteSpace(gameDir))
        {
            return false;
        }

        try
        {
            var dictPath = Path.Combine(gameDir, "Support", "Languages", GameProcessLauncher.TurkishLanguageFile);
            return File.Exists(dictPath);
        }
        catch
        {
            return false;
        }
    }

    public void LaunchHudConfigurationWindow(string? gameDirOverride = null, string? hudDirOverride = null)
    {
        var gameDir = (gameDirOverride ?? Settings.GameDir).Trim();
        var hudDir = (hudDirOverride ?? Settings.HudDirectory).Trim();
        using var proc = HudSupervisor.LaunchConfigurationWindow(
            gameDir,
            string.IsNullOrWhiteSpace(hudDir) ? null : hudDir);
    }

    public async Task SetUiLanguageAsync(string language)
    {
        var normalized = LocalizationService.NormalizeLanguage(language);
        var wasReady = string.Equals(StatusMessage, Loc["Status_Ready"], StringComparison.Ordinal);

        Loc.SetLanguage(normalized);
        Settings.UiLanguage = normalized;

        if (wasReady)
        {
            StatusMessage = Loc["Status_Ready"];
        }

        try
        {
            await LauncherSettingsStore.SaveAsync(Settings);
        }
        catch
        {
            // Non-fatal: language is still applied in memory
        }
    }

    public async Task<IntegrityGateResult?> RunVerificationAsync(bool acquireLocks = false, CancellationToken ct = default)
    {
        if (IsBusy)
        {
            return null;
        }

        if (!Directory.Exists(Settings.GameDir))
        {
            BadgeState = VerificationBadgeState.Unknown;
            StatusMessage = Loc.Format("Status_GameDirNotFound", Settings.GameDir);
            LastGateResult = null;
            IntegrityUpdated?.Invoke(this, EventArgs.Empty);
            return null;
        }

        IsBusy = true;
        StatusMessage = Loc["Status_RunningVerification"];
        try
        {
            var vaultDir = Directory.Exists(Settings.VaultDir) ? Settings.VaultDir : null;
            var gameDir = Settings.GameDir;
            var trustedKey = LauncherTrustStore.GetPinnedPublicKeyBytes();
            var result = await Task.Run(
                () => IntegrityGate.VerifyAndAcquireSessionLeaseAsync(
                    gameDir,
                    trustedKey,
                    vaultDir,
                    acquireLocks,
                    ct),
                ct);

            LastGateResult = result;
            BadgeState = result.BadgeState;
            StatusMessage = result.Passed
                ? Loc.Format("Status_VerifiedFiles", result.VerifiedFileCount)
                : Loc.Format("Status_VerificationFailed", result.Violations.Count);

            IntegrityUpdated?.Invoke(this, EventArgs.Empty);
            return result;
        }
        catch (Exception ex)
        {
            BadgeState = VerificationBadgeState.Mismatch;
            StatusMessage = Loc.Format("Status_VerificationError", ex.Message);
            IntegrityUpdated?.Invoke(this, EventArgs.Empty);
            return null;
        }
        finally
        {
            IsGameRunning = false;
            IsBusy = false;
        }
    }

    public void InvalidateVerificationCache()
    {
        LastGateResult = null;
        BadgeState = VerificationBadgeState.Unknown;
        IntegrityUpdated?.Invoke(this, EventArgs.Empty);
    }

    public async Task<LaunchResult?> LaunchGameAsync(
        string? connectEndpoint = null,
        string? companionUrl = null,
        string? directPassword = null,
        CancellationToken ct = default)
    {
        if (IsBusy)
        {
            return null;
        }

        if (!Directory.Exists(Settings.GameDir))
        {
            StatusMessage = Loc.Format("Status_GameDirNotFound", Settings.GameDir);
            return null;
        }

        IsBusy = true;
        IsGameRunning = true;
        BadgeState = VerificationBadgeState.Unknown;
        StatusMessage = string.IsNullOrWhiteSpace(connectEndpoint)
            ? Loc["Status_LaunchingSinglePlayer"]
            : Loc.Format("Status_LaunchingJoin", connectEndpoint);

        try
        {
            var localServerRunning = DedicatedSupervisor.IsRunning;
            var effectiveUseFullProc = Settings.UseFullProc || localServerRunning;
            var effectiveUseHighPrio = Settings.UseHighPrio && !localServerRunning;
            nint? clientAffinity = localServerRunning
                ? DedicatedServerSupervisor.ComputeClientDisjointAffinityMask(Environment.ProcessorCount)
                : null;

            var options = new LaunchOptions(
                GameDir: Settings.GameDir,
                DriverProfile: Settings.DriverProfile,
                TrustedPublicKey: LauncherTrustStore.GetPinnedPublicKeyBytes(),
                VaultDir: Directory.Exists(Settings.VaultDir) ? Settings.VaultDir : null,
                ConnectEndpoint: connectEndpoint,
                CompanionUrl: companionUrl,
                AuditDir: LauncherSettingsStore.AuditLogsDirectory,
                RuntimePolicy: BuildRuntimePolicy(),
                DirectJoinPassword: directPassword,
                UseFullProc: effectiveUseFullProc,
                UseHighPrio: effectiveUseHighPrio,
                EnableTurkishGameTranslation: Settings.UseTurkishGameTranslation,
                EnableInGameHud: Settings.EnableInGameHud,
                HudDirectory: string.IsNullOrWhiteSpace(Settings.HudDirectory) ? null : Settings.HudDirectory,
                ProcessorAffinity: clientAffinity,
                ForceNormalPriority: localServerRunning);

            var companion = string.IsNullOrWhiteSpace(companionUrl) ? null : CompanionClient;
            var result = await Task.Run(
                () => ProcessLauncher.LaunchAndWaitAsync(
                    options,
                    companion,
                    ct,
                    onSessionLocked: () =>
                    {
                        var dispatcher = System.Windows.Application.Current?.Dispatcher;
                        if (dispatcher is not null && !dispatcher.HasShutdownStarted)
                        {
                            dispatcher.BeginInvoke(() => BadgeState = VerificationBadgeState.Locked);
                        }
                    },
                    hudSupervisor: HudSupervisor,
                    onWarning: warning =>
                    {
                        var dispatcher = System.Windows.Application.Current?.Dispatcher;
                        if (dispatcher is not null && !dispatcher.HasShutdownStarted)
                        {
                            dispatcher.BeginInvoke(() => StatusMessage = Loc.Format("Status_LaunchWarning", warning));
                        }
                    }),
                ct);

            LastGateResult = result.GateResult;
            // After rFactor.exe exits and lease is disposed, reset badge to Verified if gate passed (not stuck on Locked).
            BadgeState = result.GateResult.Passed
                ? VerificationBadgeState.Verified
                : result.GateResult.BadgeState;

            // If this was a fresh PC and the player just created their first profile inside rFactor, pick it up.
            var previousProfile = Settings.DriverProfile;
            TryAutoSelectFirstProfile();
            if (!string.Equals(previousProfile, Settings.DriverProfile, StringComparison.OrdinalIgnoreCase))
            {
                try { await LauncherSettingsStore.SaveAsync(Settings); } catch { }
                SettingsChanged?.Invoke(this, EventArgs.Empty);
            }

            IntegrityUpdated?.Invoke(this, EventArgs.Empty);

            StatusMessage = result.Launched
                ? Loc.Format("Status_SessionEnded", result.ExitCode ?? 0, result.AuditRecord?.Replays.Count ?? 0)
                : Loc.Format("Status_LaunchBlocked", result.Error);

            return result;
        }
        catch (Exception ex) when (!string.IsNullOrWhiteSpace(companionUrl) && ex is System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            StatusMessage = Loc.Format("Status_CompanionUnreachable", companionUrl);
            return null;
        }
        catch (Exception ex)
        {
            BadgeState = VerificationBadgeState.Mismatch;
            StatusMessage = Loc.Format("Status_LaunchFailed", ex.Message);
            return null;
        }
        finally
        {
            IsGameRunning = false;
            IsBusy = false;
        }
    }

    public async Task SaveSettingsAsync()
    {
        var pathsChanged =
            !string.Equals(_lastSavedGameDir, Settings.GameDir, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_lastSavedVaultDir, Settings.VaultDir, StringComparison.OrdinalIgnoreCase);

        await LauncherSettingsStore.SaveAsync(Settings);

        if (pathsChanged)
        {
            _lastSavedGameDir = Settings.GameDir;
            _lastSavedVaultDir = Settings.VaultDir;
            LastGateResult = null;
            BadgeState = VerificationBadgeState.Unknown;
            IntegrityUpdated?.Invoke(this, EventArgs.Empty);
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        HudSupervisor.Dispose();
        DedicatedSupervisor.Dispose();
        HttpClient.Dispose();
    }
}
