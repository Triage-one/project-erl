using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rf1Launcher.Core.Updating;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed record UpdaterConfig
{
    public string LauncherRepoOwner { get; init; } = "Triage-one";
    public string LauncherRepoName { get; init; } = "project-erl";
    public string ModRepoOwner { get; init; } = "Triage-one";
    public string ModRepoName { get; init; } = "project-erl";
    public string LocalModVersion { get; init; } = "v4.1.0";
    public bool AutoCheckOnStartup { get; init; } = true;
}

public sealed class UpdateLocalizedStrings : INotifyPropertyChanged
{
    private readonly LocalizationService _loc = LocalizationService.Instance;

    private static readonly Dictionary<string, string> Turkish = new(StringComparer.Ordinal)
    {
        ["Upd_PageTitle"] = "OTOMATİK GÜNCELLEME VE DELTA İNDİRİCİ",
        ["Upd_PageSubtitle"] = "GitHub Releases üzerinden Başlatıcı ve Oyun/Mod paketlerini ayrı ayrı kontrol eder; mod güncellemelerinde yalnızca değişen dosyaları indirir.",
        ["Upd_CheckAll"] = "TÜMÜNÜ KONTROL ET",
        ["Upd_CheckLauncher"] = "BAŞLATICIYI KONTROL ET",
        ["Upd_CheckMod"] = "MODU KONTROL ET",
        ["Upd_AutoCheckStartup"] = "Açılışta güncellemeleri otomatik kontrol et",
        ["Upd_LauncherCardTitle"] = "BAŞLATICI OTOMATİK GÜNCELLEMESİ",
        ["Upd_ModCardTitle"] = "OYUN / MOD DELTA GÜNCELLEMESİ",
        ["Upd_RepoConfigTitle"] = "GITHUB DEPO YAPILANDIRMASI",
        ["Upd_LauncherRepoLabel"] = "Başlatıcı Deposu (Sahip / Depo)",
        ["Upd_ModRepoLabel"] = "Oyun/Mod Deposu (Sahip / Depo)",
        ["Upd_LocalModVerLabel"] = "Yerel Mod Sürümü",
        ["Upd_SaveConfig"] = "YAPILANDIRMAYI KAYDET",
        ["Upd_LocalVersion"] = "Yerel Sürüm",
        ["Upd_LatestVersion"] = "Son Sürüm",
        ["Upd_Status"] = "Durum",
        ["Upd_ReleaseNotes"] = "Sürüm Notları",
        ["Upd_OpenReleasePage"] = "GITHUB'DA AÇ",
        ["Upd_UpdateLauncherBtn"] = "BAŞLATICIYI GÜNCELLE VE YENİDEN BAŞLAT",
        ["Upd_ApplyModDeltaBtn"] = "DEĞİŞEN MOD DOSYALARINI İNDİR",
        ["Upd_ProgressSection"] = "İNDİRME VE DOĞRULAMA İLERLEMESİ",
        ["Upd_CurrentFile"] = "Aktif Dosya",
        ["Upd_RetryBtn"] = "YENİDEN DENE",
        ["Upd_CancelBtn"] = "İPTAL",
        ["Upd_DeltaPreviewTitle"] = "İNDİRİLECEK DEĞİŞEN / EKSİK DOSYALAR",
        ["Upd_ColPath"] = "Göreli Yol",
        ["Upd_ColSize"] = "Boyut",
        ["Upd_ColSha256"] = "SHA-256",
        ["Upd_ColOptional"] = "İsteğe Bağlı",
        ["Upd_StatusNotChecked"] = "Henüz kontrol edilmedi",
        ["Upd_StatusChecking"] = "Kontrol ediliyor...",
        ["Upd_StatusUpToDate"] = "GÜNCEL",
        ["Upd_StatusAvailable"] = "GÜNCELLEME MEVCUT",
        ["Upd_StatusOffline"] = "ÇEVRİMDIŞI",
        ["Upd_StatusRateLimited"] = "HIZ SINIRI (RATE LIMIT)",
        ["Upd_StatusError"] = "HATA",
        ["Upd_MsgUpToDate"] = "En güncel sürüm ({0}) kullanılıyor.",
        ["Upd_MsgAvailable"] = "Yeni sürüm mevcut: {0} (mevcut: {1}).",
        ["Upd_MsgOffline"] = "Çevrimdışı veya ağ erişilemiyor. Daha sonra tekrar deneyin.",
        ["Upd_MsgRateLimited"] = "GitHub API istek limiti aşıldı.{0}",
        ["Upd_MsgModDeltaReady"] = "{0} dosya indirilecek ({1}), {2} değişmeyen dosya atlanacak.",
        ["Upd_MsgModUpToDate"] = "Oyun/Mod dosyaları güncel ({0} dosya doğrulandı, tam indirme gerekmiyor).",
        ["Upd_MsgConfigSaved"] = "Güncelleyici yapılandırması kaydedildi: {0}",
        ["Upd_BannerOpenUpdates"] = "GÜNCELLEMELERİ AÇ",
        ["Upd_BannerDismiss"] = "KAPAT",
        ["Upd_BannerTitleAvailable"] = "GÜNCELLEME MEVCUT",
        ["Upd_MsgCancelled"] = "Güncelleme işlemi iptal edildi.",
        ["Upd_MsgNoReleaseNotes"] = "Sürüm notu yok.",
        ["Upd_PlayerTitle"] = "GÜNCELLEMELER",
        ["Upd_PlayerSubtitle"] = "Oyununuzun ve başlatıcınızın her zaman en güncel sürümde kalmasını sağlar.",
        ["Upd_PlayerUpdateNow"] = "ŞİMDİ GÜNCELLE",
        ["Upd_PlayerCheckBtn"] = "GÜNCELLEMELERİ KONTROL ET",
        ["Upd_PlayerUpToDateHeadline"] = "Oyun ve başlatıcı güncel",
        ["Upd_PlayerUpToDateDesc"] = "Yeni bir güncelleme bulunamadı. Yarışmaya hazırsınız.",
        ["Upd_PlayerAvailableHeadline"] = "Yeni güncelleme mevcut ({0})",
        ["Upd_PlayerAvailableDesc"] = "Tek tıkla güncelleyebilirsiniz. Yalnızca değişen dosyalar indirilir, ayarlarınız korunur.",
        ["Upd_PlayerCheckingHeadline"] = "Güncellemeler kontrol ediliyor...",
        ["Upd_PlayerWhatsNew"] = "YENİLİKLER (SÜRÜM NOTLARI)",
        ["Upd_PlayerLauncherVer"] = "Başlatıcı",
        ["Upd_PlayerGameVer"] = "Oyun Paketi",
        ["Upd_PlayerFilesToUpdate"] = "GÜNCELLENECEK DOSYALAR",
        ["Upd_PlayerInstallGameNow"] = "OYUNU İNDİR VE KUR",
        ["Upd_PlayerInstallHeadline"] = "Oyun kurulu değil — tek tıkla kur ({0})",
        ["Upd_PlayerInstallDesc"] = "Tüm oyun dosyaları ve HUD paketi otomatik indirilir, SHA-256 ile doğrulanır ve kurulur. Elle ZIP açmanıza gerek yoktur.",
        ["Upd_PlayerInstallLocation"] = "Kurulum Klasörü"
    };

    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["Upd_PageTitle"] = "AUTO-UPDATE & DELTA PATCHER",
        ["Upd_PageSubtitle"] = "Checks Launcher and Game/Mod GitHub Releases separately; mod updates download ONLY missing or changed files.",
        ["Upd_CheckAll"] = "CHECK ALL UPDATES",
        ["Upd_CheckLauncher"] = "CHECK LAUNCHER",
        ["Upd_CheckMod"] = "CHECK GAME / MOD",
        ["Upd_AutoCheckStartup"] = "Automatically check for updates on startup",
        ["Upd_LauncherCardTitle"] = "LAUNCHER AUTO-UPDATE",
        ["Upd_ModCardTitle"] = "GAME / MOD DELTA UPDATE",
        ["Upd_RepoConfigTitle"] = "GITHUB REPOSITORY CONFIGURATION",
        ["Upd_LauncherRepoLabel"] = "Launcher Repo (Owner / Repo)",
        ["Upd_ModRepoLabel"] = "Game/Mod Repo (Owner / Repo)",
        ["Upd_LocalModVerLabel"] = "Local Mod Version",
        ["Upd_SaveConfig"] = "SAVE CONFIG",
        ["Upd_LocalVersion"] = "Local Version",
        ["Upd_LatestVersion"] = "Latest Release",
        ["Upd_Status"] = "Status",
        ["Upd_ReleaseNotes"] = "Release Notes",
        ["Upd_OpenReleasePage"] = "OPEN ON GITHUB",
        ["Upd_UpdateLauncherBtn"] = "DOWNLOAD & UPDATE LAUNCHER",
        ["Upd_ApplyModDeltaBtn"] = "DOWNLOAD CHANGED MOD FILES",
        ["Upd_ProgressSection"] = "DOWNLOAD & VERIFICATION PROGRESS",
        ["Upd_CurrentFile"] = "Current File",
        ["Upd_RetryBtn"] = "RETRY",
        ["Upd_CancelBtn"] = "CANCEL",
        ["Upd_DeltaPreviewTitle"] = "CHANGED / MISSING FILES TO DOWNLOAD",
        ["Upd_ColPath"] = "Relative Path",
        ["Upd_ColSize"] = "Size",
        ["Upd_ColSha256"] = "SHA-256",
        ["Upd_ColOptional"] = "Optional",
        ["Upd_StatusNotChecked"] = "Not checked yet",
        ["Upd_StatusChecking"] = "Checking...",
        ["Upd_StatusUpToDate"] = "UP TO DATE",
        ["Upd_StatusAvailable"] = "UPDATE AVAILABLE",
        ["Upd_StatusOffline"] = "OFFLINE",
        ["Upd_StatusRateLimited"] = "RATE LIMITED",
        ["Upd_StatusError"] = "ERROR",
        ["Upd_MsgUpToDate"] = "You are running the latest version ({0}).",
        ["Upd_MsgAvailable"] = "New version available: {0} (current: {1}).",
        ["Upd_MsgOffline"] = "Offline or GitHub unreachable. Safe to continue playing.",
        ["Upd_MsgRateLimited"] = "GitHub API rate limit reached.{0}",
        ["Upd_MsgModDeltaReady"] = "{0} file(s) to download ({1}), {2} unchanged file(s) skipped.",
        ["Upd_MsgModUpToDate"] = "Game/Mod files are up to date ({0} file(s) verified, no full redownload needed).",
        ["Upd_MsgConfigSaved"] = "Updater configuration saved to {0}",
        ["Upd_BannerOpenUpdates"] = "VIEW UPDATES",
        ["Upd_BannerDismiss"] = "DISMISS",
        ["Upd_BannerTitleAvailable"] = "UPDATE AVAILABLE",
        ["Upd_MsgCancelled"] = "Update operation cancelled.",
        ["Upd_MsgNoReleaseNotes"] = "No release notes provided.",
        ["Upd_PlayerTitle"] = "UPDATES",
        ["Upd_PlayerSubtitle"] = "Keeps your game and launcher up to date automatically.",
        ["Upd_PlayerUpdateNow"] = "UPDATE NOW",
        ["Upd_PlayerCheckBtn"] = "CHECK FOR UPDATES",
        ["Upd_PlayerUpToDateHeadline"] = "Game and launcher are up to date",
        ["Upd_PlayerUpToDateDesc"] = "No new updates found. You are ready to race.",
        ["Upd_PlayerAvailableHeadline"] = "New update available ({0})",
        ["Upd_PlayerAvailableDesc"] = "Click 'Update Now' to install. Only changed files are downloaded and your settings stay safe.",
        ["Upd_PlayerCheckingHeadline"] = "Checking for updates...",
        ["Upd_PlayerWhatsNew"] = "WHAT'S NEW (RELEASE NOTES)",
        ["Upd_PlayerLauncherVer"] = "Launcher",
        ["Upd_PlayerGameVer"] = "Game Pack",
        ["Upd_PlayerFilesToUpdate"] = "FILES TO UPDATE",
        ["Upd_PlayerInstallGameNow"] = "DOWNLOAD & INSTALL GAME",
        ["Upd_PlayerInstallHeadline"] = "Game not installed yet — one-click install ({0})",
        ["Upd_PlayerInstallDesc"] = "Downloads, verifies (SHA-256), and installs the complete game and HUD bundle automatically — no manual ZIP extraction needed.",
        ["Upd_PlayerInstallLocation"] = "Install Folder"
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key]
    {
        get
        {
            var dict = _loc.IsEnglish ? English : Turkish;
            if (dict.TryGetValue(key, out var value))
            {
                return value;
            }

            return English.TryGetValue(key, out var fallback) ? fallback : key;
        }
    }

    public string Format(string key, params object?[] args) =>
        string.Format(this[key], args);

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }
}

public sealed partial class UpdaterViewModel : ObservableObject, IDisposable
{
    private enum RetryOperationKind
    {
        None,
        CheckAll,
        CheckLauncher,
        CheckMod,
        ApplyLauncher,
        ApplyMod
    }

    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly SolidColorBrush BrushNeutral = CreateFrozenBrush(0x7D, 0x85, 0x90);
    private static readonly SolidColorBrush BrushSuccess = CreateFrozenBrush(0x2E, 0x9E, 0x5B);
    private static readonly SolidColorBrush BrushAccent = CreateFrozenBrush(0xF2, 0x65, 0x22);
    private static readonly SolidColorBrush BrushWarning = CreateFrozenBrush(0xD9, 0x9B, 0x26);
    private static readonly SolidColorBrush BrushError = CreateFrozenBrush(0xD9, 0x38, 0x3A);

    private readonly LauncherContext _context;
    private readonly GitHubReleaseClient _releaseClient;
    private readonly bool _ownsReleaseClient;
    private readonly LauncherUpdateService _launcherUpdateService;
    private readonly ModDeltaUpdateService _modDeltaUpdateService;
    private readonly string _configFilePath;
    private readonly Action? _requestShutdownAction;

    private LauncherUpdateCheckResult? _lastLauncherCheck;
    private ModDeltaCheckResult? _lastModCheck;
    private CancellationTokenSource? _activeOpCts;
    private RetryOperationKind _lastFailedOperation = RetryOperationKind.None;

    public UpdateLocalizedStrings Strings { get; } = new();

    public event EventHandler? NavigateToUpdatesRequested;

    [ObservableProperty]
    private string _launcherRepoOwner = "Triage-one";

    [ObservableProperty]
    private string _launcherRepoName = "project-erl";

    [ObservableProperty]
    private string _modRepoOwner = "Triage-one";

    [ObservableProperty]
    private string _modRepoName = "project-erl";

    [ObservableProperty]
    private string _launcherLocalVersion = "v4.1.0";

    [ObservableProperty]
    private string _launcherLatestTag = "-";

    [ObservableProperty]
    private string _launcherStatusBadgeText = string.Empty;

    [ObservableProperty]
    private Brush _launcherStatusBrush = BrushNeutral;

    [ObservableProperty]
    private string _launcherStatusMessage = string.Empty;

    [ObservableProperty]
    private string _launcherReleaseNotes = string.Empty;

    [ObservableProperty]
    private string _launcherReleaseUrl = string.Empty;

    [ObservableProperty]
    private bool _isLauncherUpdateAvailable;

    [ObservableProperty]
    private string _modLocalVersion = "v4.1.0";

    [ObservableProperty]
    private string _modLatestTag = "-";

    [ObservableProperty]
    private string _modStatusBadgeText = string.Empty;

    [ObservableProperty]
    private Brush _modStatusBrush = BrushNeutral;

    [ObservableProperty]
    private string _modStatusMessage = string.Empty;

    [ObservableProperty]
    private string _modReleaseNotes = string.Empty;

    [ObservableProperty]
    private string _modReleaseUrl = string.Empty;

    [ObservableProperty]
    private bool _isModUpdateAvailable;

    [ObservableProperty]
    private int _modSkippedUnchangedCount;

    [ObservableProperty]
    private string _modDeltaSummaryText = string.Empty;

    [ObservableProperty]
    private bool _autoCheckOnStartup = true;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _currentFileLabel = "-";

    [ObservableProperty]
    private string _bytesProgressText = "0 B / 0 B";

    [ObservableProperty]
    private string _transferStatsText = string.Empty;

    [ObservableProperty]
    private string _filesProgressText = "0 / 0";

    [ObservableProperty]
    private string _progressMessage = string.Empty;

    [ObservableProperty]
    private bool _isWorking;

    [ObservableProperty]
    private bool _canRetry;

    [ObservableProperty]
    private bool _isBannerDismissed;

    [ObservableProperty]
    private bool _isBannerVisible;

    [ObservableProperty]
    private string _bannerHeadline = string.Empty;

    [ObservableProperty]
    private string _bannerDetails = string.Empty;

    public bool HasAnyUpdateAvailable => IsLauncherUpdateAvailable || IsModUpdateAvailable;
    public bool ShowProgressCard => IsWorking || CanRetry;
    public bool HasModChangedFiles => ModChangedFiles.Count > 0;
    public bool IsFullGameInstallNeeded => ModDeltaUpdateService.IsFullGameInstallRequired(_context.Settings.GameDir);
    public string InstallTargetPathText => ResolveTargetGameDir();

    public string UnifiedPrimaryActionText =>
        IsFullGameInstallNeeded && IsModUpdateAvailable
            ? Strings["Upd_PlayerInstallGameNow"]
            : Strings["Upd_PlayerUpdateNow"];

    public string UnifiedBadgeText =>
        IsWorking ? Strings["Upd_StatusChecking"] :
        HasAnyUpdateAvailable ? Strings["Upd_StatusAvailable"] :
        !string.IsNullOrWhiteSpace(ModStatusBadgeText) ? ModStatusBadgeText : LauncherStatusBadgeText;

    public Brush UnifiedBadgeBrush =>
        IsWorking ? BrushNeutral :
        HasAnyUpdateAvailable ? (IsLauncherUpdateAvailable ? LauncherStatusBrush : ModStatusBrush) :
        ModStatusBrush;

    public string UnifiedHeadline
    {
        get
        {
            if (IsWorking)
            {
                return Strings["Upd_PlayerCheckingHeadline"];
            }

            if (IsFullGameInstallNeeded && IsModUpdateAvailable)
            {
                var tag = !string.IsNullOrWhiteSpace(ModLatestTag) && ModLatestTag != "-"
                    ? ModLatestTag
                    : LauncherLatestTag;
                return string.Format(Strings["Upd_PlayerInstallHeadline"], tag);
            }

            if (HasAnyUpdateAvailable)
            {
                var tag = IsLauncherUpdateAvailable && !string.IsNullOrWhiteSpace(LauncherLatestTag) && LauncherLatestTag != "-"
                    ? LauncherLatestTag
                    : ModLatestTag;
                return string.Format(Strings["Upd_PlayerAvailableHeadline"], tag);
            }

            if (string.Equals(UnifiedBadgeText, Strings["Upd_StatusUpToDate"], StringComparison.OrdinalIgnoreCase))
            {
                return Strings["Upd_PlayerUpToDateHeadline"];
            }

            return !string.IsNullOrWhiteSpace(ModStatusBadgeText) ? ModStatusBadgeText : Strings["Upd_StatusNotChecked"];
        }
    }

    public string UnifiedDescription
    {
        get
        {
            if (IsWorking)
            {
                return ProgressMessage;
            }

            if (IsFullGameInstallNeeded && IsModUpdateAvailable)
            {
                return Strings["Upd_PlayerInstallDesc"];
            }

            if (HasAnyUpdateAvailable)
            {
                return Strings["Upd_PlayerAvailableDesc"];
            }

            if (string.Equals(UnifiedBadgeText, Strings["Upd_StatusUpToDate"], StringComparison.OrdinalIgnoreCase))
            {
                return Strings["Upd_PlayerUpToDateDesc"];
            }

            return !string.IsNullOrWhiteSpace(ModStatusMessage) ? ModStatusMessage : LauncherStatusMessage;
        }
    }

    public string UnifiedReleaseNotes =>
        !string.IsNullOrWhiteSpace(LauncherReleaseNotes) && LauncherReleaseNotes != Strings["Upd_MsgNoReleaseNotes"]
            ? LauncherReleaseNotes
            : ModReleaseNotes;

    public ObservableCollection<ModDeltaFileEntry> ModChangedFiles { get; } = new();

    public UpdaterViewModel(LauncherContext context)
        : this(
            context,
            localLauncherVersionOverride: null,
            releaseClientOverride: null,
            launcherUpdateServiceOverride: null,
            modDeltaUpdateServiceOverride: null,
            configFilePathOverride: null,
            requestShutdownAction: null)
    {
    }

    public UpdaterViewModel(
        LauncherContext context,
        string? localLauncherVersionOverride,
        GitHubReleaseClient? releaseClientOverride,
        LauncherUpdateService? launcherUpdateServiceOverride,
        ModDeltaUpdateService? modDeltaUpdateServiceOverride,
        string? configFilePathOverride,
        Action? requestShutdownAction = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _requestShutdownAction = requestShutdownAction;
        _configFilePath = string.IsNullOrWhiteSpace(configFilePathOverride)
            ? Path.Combine(LauncherSettingsStore.AppDataDirectory, "updater-config.json")
            : configFilePathOverride;

        _launcherLocalVersion = string.IsNullOrWhiteSpace(localLauncherVersionOverride)
            ? ResolveAssemblyLauncherVersion()
            : SemanticVersionComparer.NormalizeTag(localLauncherVersionOverride);

        LoadConfigFromDisk();

        if (releaseClientOverride is not null)
        {
            _releaseClient = releaseClientOverride;
            _ownsReleaseClient = false;
            _releaseClient.IsDryRun = false;
        }
        else
        {
            _releaseClient = new GitHubReleaseClient(isDryRun: false);
            _ownsReleaseClient = true;
        }

        _launcherUpdateService = launcherUpdateServiceOverride ?? new LauncherUpdateService(_releaseClient);
        _modDeltaUpdateService = modDeltaUpdateServiceOverride ?? new ModDeltaUpdateService(_releaseClient);

        _launcherStatusBadgeText = Strings["Upd_StatusNotChecked"];
        _launcherStatusMessage = Strings["Upd_StatusNotChecked"];
        _modStatusBadgeText = Strings["Upd_StatusNotChecked"];
        _modStatusMessage = Strings["Upd_StatusNotChecked"];
        _launcherReleaseNotes = Strings["Upd_MsgNoReleaseNotes"];
        _modReleaseNotes = Strings["Upd_MsgNoReleaseNotes"];

        ModChangedFiles.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasModChangedFiles));
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(IsLauncherUpdateAvailable)
                or nameof(IsModUpdateAvailable)
                or nameof(IsWorking)
                or nameof(CanRetry)
                or nameof(LauncherStatusBadgeText)
                or nameof(ModStatusBadgeText)
                or nameof(LauncherStatusBrush)
                or nameof(ModStatusBrush)
                or nameof(LauncherStatusMessage)
                or nameof(ModStatusMessage)
                or nameof(LauncherLatestTag)
                or nameof(ModLatestTag)
                or nameof(LauncherReleaseNotes)
                or nameof(ModReleaseNotes)
                or nameof(ProgressMessage))
            {
                NotifyUnifiedSummaryChanged();
            }
        };

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        LocalizationService.Instance.LanguageChanged += (_, _) => NotifyUnifiedSummaryChanged();
    }

    partial void OnIsWorkingChanged(bool value)
    {
        CheckAllUpdatesCommand.NotifyCanExecuteChanged();
        CheckLauncherUpdateCommand.NotifyCanExecuteChanged();
        CheckModUpdateCommand.NotifyCanExecuteChanged();
        DownloadAndApplyLauncherUpdateCommand.NotifyCanExecuteChanged();
        ApplyModDeltaUpdateCommand.NotifyCanExecuteChanged();
        CancelOperationCommand.NotifyCanExecuteChanged();
        RetryLastCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsLauncherUpdateAvailableChanged(bool value) => UpdateBannerState();
    partial void OnIsModUpdateAvailableChanged(bool value) => UpdateBannerState();
    partial void OnIsBannerDismissedChanged(bool value) => UpdateBannerState();

    private bool CanStartOperation() => !IsWorking;
    private bool CanCancelOperation() => IsWorking;
    private bool CanRetryOperation() => !IsWorking && CanRetry;

    /// <summary>
    /// Non-blocking startup update check. Never throws or crashes on offline/rate-limit/error states.
    /// </summary>
    public async Task CheckOnStartupAsync(CancellationToken ct = default)
    {
        if (!AutoCheckOnStartup)
        {
            return;
        }

        try
        {
            await CheckAllUpdatesInternalAsync(ct);
        }
        catch
        {
            // Startup check must never surface unhandled exceptions.
        }
    }

    partial void OnAutoCheckOnStartupChanged(bool value)
    {
        try
        {
            if (SaveUpdaterConfigCommand.CanExecute(null))
            {
                SaveUpdaterConfigCommand.Execute(null);
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    private void NotifyUnifiedSummaryChanged()
    {
        OnPropertyChanged(nameof(HasAnyUpdateAvailable));
        OnPropertyChanged(nameof(ShowProgressCard));
        OnPropertyChanged(nameof(IsFullGameInstallNeeded));
        OnPropertyChanged(nameof(InstallTargetPathText));
        OnPropertyChanged(nameof(UnifiedPrimaryActionText));
        OnPropertyChanged(nameof(UnifiedBadgeText));
        OnPropertyChanged(nameof(UnifiedBadgeBrush));
        OnPropertyChanged(nameof(UnifiedHeadline));
        OnPropertyChanged(nameof(UnifiedDescription));
        OnPropertyChanged(nameof(UnifiedReleaseNotes));
        UpdateAllNowCommand.NotifyCanExecuteChanged();
    }

    private bool CanUpdateAllNow() => !IsWorking && HasAnyUpdateAvailable;

    [RelayCommand(CanExecute = nameof(CanUpdateAllNow))]
    private async Task UpdateAllNowAsync()
    {
        if (IsModUpdateAvailable && ApplyModDeltaUpdateCommand.CanExecute(null))
        {
            await ApplyModDeltaUpdateCommand.ExecuteAsync(null);
        }

        if (IsLauncherUpdateAvailable && DownloadAndApplyLauncherUpdateCommand.CanExecute(null))
        {
            await DownloadAndApplyLauncherUpdateCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private Task CheckAllUpdatesAsync() => CheckAllUpdatesInternalAsync(CancellationToken.None);

    private async Task CheckAllUpdatesInternalAsync(CancellationToken externalCt)
    {
        if (IsWorking)
        {
            return;
        }

        using var cts = BeginOperation(externalCt);
        var ct = cts.Token;
        IsWorking = true;
        CanRetry = false;
        _lastFailedOperation = RetryOperationKind.None;

        try
        {
            LauncherStatusBadgeText = Strings["Upd_StatusChecking"];
            ModStatusBadgeText = Strings["Upd_StatusChecking"];
            ProgressMessage = Strings["Upd_StatusChecking"];

            await CheckLauncherInternalAsync(ct);
            await CheckModInternalAsync(ct);

            if (_lastLauncherCheck?.Status is UpdateCheckStatus.Offline or UpdateCheckStatus.RateLimited or UpdateCheckStatus.Error ||
                _lastModCheck?.Status is UpdateCheckStatus.Offline or UpdateCheckStatus.RateLimited or UpdateCheckStatus.Error)
            {
                _lastFailedOperation = RetryOperationKind.CheckAll;
                CanRetry = true;
            }
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = Strings["Upd_MsgCancelled"];
        }
        finally
        {
            EndOperation(cts);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task CheckLauncherUpdateAsync()
    {
        if (IsWorking) return;
        using var cts = BeginOperation(CancellationToken.None);
        IsWorking = true;
        CanRetry = false;
        _lastFailedOperation = RetryOperationKind.None;

        try
        {
            LauncherStatusBadgeText = Strings["Upd_StatusChecking"];
            await CheckLauncherInternalAsync(cts.Token);
            if (_lastLauncherCheck?.Status is UpdateCheckStatus.Offline or UpdateCheckStatus.RateLimited or UpdateCheckStatus.Error)
            {
                _lastFailedOperation = RetryOperationKind.CheckLauncher;
                CanRetry = true;
            }
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = Strings["Upd_MsgCancelled"];
        }
        finally
        {
            EndOperation(cts);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task CheckModUpdateAsync()
    {
        if (IsWorking) return;
        using var cts = BeginOperation(CancellationToken.None);
        IsWorking = true;
        CanRetry = false;
        _lastFailedOperation = RetryOperationKind.None;

        try
        {
            ModStatusBadgeText = Strings["Upd_StatusChecking"];
            await CheckModInternalAsync(cts.Token);
            if (_lastModCheck?.Status is UpdateCheckStatus.Offline or UpdateCheckStatus.RateLimited or UpdateCheckStatus.Error)
            {
                _lastFailedOperation = RetryOperationKind.CheckMod;
                CanRetry = true;
            }
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = Strings["Upd_MsgCancelled"];
        }
        finally
        {
            EndOperation(cts);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task DownloadAndApplyLauncherUpdateAsync()
    {
        if (IsWorking) return;
        using var cts = BeginOperation(CancellationToken.None);
        IsWorking = true;
        CanRetry = false;
        _lastFailedOperation = RetryOperationKind.None;
        ResetProgress(Strings["Upd_StatusChecking"]);

        try
        {
            if (_lastLauncherCheck?.Release is null || _lastLauncherCheck.Status != UpdateCheckStatus.UpdateAvailable)
            {
                await CheckLauncherInternalAsync(cts.Token);
            }

            if (_lastLauncherCheck?.Release is null || _lastLauncherCheck.Status != UpdateCheckStatus.UpdateAvailable)
            {
                if (_lastLauncherCheck?.Status is UpdateCheckStatus.Offline or UpdateCheckStatus.RateLimited or UpdateCheckStatus.Error)
                {
                    _lastFailedOperation = RetryOperationKind.ApplyLauncher;
                    CanRetry = true;
                }
                return;
            }

            var progress = CreateProgressReporter();
            var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Rf1Launcher.UI.exe");
            var stageResult = await _launcherUpdateService.DownloadAndStageUpdateAsync(
                _lastLauncherCheck.Release,
                AppContext.BaseDirectory,
                exePath,
                progress,
                ct: cts.Token);

            LauncherStatusMessage = stageResult.Message;
            ProgressMessage = stageResult.Message;

            if (!stageResult.Success || stageResult.Plan is null)
            {
                LauncherStatusBadgeText = Strings["Upd_StatusError"];
                LauncherStatusBrush = BrushError;
                _lastFailedOperation = RetryOperationKind.ApplyLauncher;
                CanRetry = true;
                return;
            }

            _launcherUpdateService.LaunchHelperAndSignalExit(
                stageResult.Plan,
                _requestShutdownAction ?? (() =>
                {
                    var app = System.Windows.Application.Current;
                    if (app is not null)
                    {
                        app.Dispatcher.BeginInvoke(() => app.Shutdown());
                    }
                }));
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = Strings["Upd_MsgCancelled"];
        }
        catch (Exception ex)
        {
            LauncherStatusBadgeText = Strings["Upd_StatusError"];
            LauncherStatusBrush = BrushError;
            LauncherStatusMessage = ex.Message;
            ProgressMessage = ex.Message;
            _lastFailedOperation = RetryOperationKind.ApplyLauncher;
            CanRetry = true;
        }
        finally
        {
            EndOperation(cts);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task ApplyModDeltaUpdateAsync()
    {
        if (IsWorking) return;
        using var cts = BeginOperation(CancellationToken.None);
        IsWorking = true;
        CanRetry = false;
        _lastFailedOperation = RetryOperationKind.None;
        ResetProgress(Strings["Upd_StatusChecking"]);

        try
        {
            if (_lastModCheck?.Release is null || _lastModCheck.Manifest is null)
            {
                await CheckModInternalAsync(cts.Token);
            }

            if (_lastModCheck?.Release is null || _lastModCheck.Manifest is null)
            {
                if (_lastModCheck?.Status is UpdateCheckStatus.Offline or UpdateCheckStatus.RateLimited or UpdateCheckStatus.Error)
                {
                    _lastFailedOperation = RetryOperationKind.ApplyMod;
                    CanRetry = true;
                }
                return;
            }

            var targetGameDir = ResolveTargetGameDir();
            var progress = CreateProgressReporter();
            if (_lastModCheck.Status == UpdateCheckStatus.UpdateAvailable &&
                (_lastModCheck.ChangedFiles.Count > 0 || _lastModCheck.DeletedPaths.Count > 0))
            {
                Directory.CreateDirectory(targetGameDir);
                var applyResult = await _modDeltaUpdateService.ApplyDeltaUpdateAsync(
                    _lastModCheck,
                    targetGameDir,
                    progress,
                    ct: cts.Token);

                ModStatusMessage = applyResult.Message;
                ProgressMessage = applyResult.Message;

                if (!applyResult.Success)
                {
                    ModStatusBadgeText = Strings["Upd_StatusError"];
                    ModStatusBrush = BrushError;
                    _lastFailedOperation = RetryOperationKind.ApplyMod;
                    CanRetry = true;
                    return;
                }

                // Persist newly installed GameDir (and VaultDir sibling) for Zero-to-Play fresh installs
                if (!string.Equals(_context.Settings.GameDir, targetGameDir, StringComparison.OrdinalIgnoreCase))
                {
                    _context.Settings.GameDir = targetGameDir;
                    var parentDir = Directory.GetParent(targetGameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))?.FullName;
                    if (!string.IsNullOrWhiteSpace(parentDir) && string.IsNullOrWhiteSpace(_context.Settings.VaultDir))
                    {
                        _context.Settings.VaultDir = Path.Combine(parentDir, "vault");
                    }
                    await _context.SaveSettingsAsync();
                }
            }

            // Ensure RFE weather config (BroadcastPort=1975 for F1CSpray) exists
            Rf1Launcher.Core.Dedicated.RfactorConfigManager.EnsureRfeWeatherConfig(targetGameDir);

            // If bundled HUD (hud\_python\pythonw.exe) is missing and release includes HudBundle*.zip, install it automatically
            if (!_releaseClient.IsDryRun && IsHudMissingWithReleaseBundle(_lastModCheck.Release, targetGameDir))
            {
                var hudAsset = FindHudBundleAsset(_lastModCheck.Release)!;
                await DownloadAndInstallHudBundleAsync(hudAsset, targetGameDir, progress, cts.Token);
            }

            if (!_releaseClient.IsDryRun &&
                _lastModCheck.LatestVersion is string latestVer &&
                !string.IsNullOrWhiteSpace(latestVer) &&
                latestVer != "-")
            {
                ModLocalVersion = latestVer;
            }

            _context.InvalidateVerificationCache();
            await CheckModInternalAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = Strings["Upd_MsgCancelled"];
        }
        catch (Exception ex)
        {
            ModStatusBadgeText = Strings["Upd_StatusError"];
            ModStatusBrush = BrushError;
            ModStatusMessage = ex.Message;
            ProgressMessage = ex.Message;
            _lastFailedOperation = RetryOperationKind.ApplyMod;
            CanRetry = true;
        }
        finally
        {
            EndOperation(cts);
        }
    }

    [RelayCommand]
    private async Task SaveUpdaterConfigAsync()
    {
        var cfg = new UpdaterConfig
        {
            LauncherRepoOwner = LauncherRepoOwner.Trim(),
            LauncherRepoName = LauncherRepoName.Trim(),
            ModRepoOwner = ModRepoOwner.Trim(),
            ModRepoName = ModRepoName.Trim(),
            LocalModVersion = string.IsNullOrWhiteSpace(ModLocalVersion) ? "v4.1.0" : ModLocalVersion.Trim(),
            AutoCheckOnStartup = AutoCheckOnStartup
        };

        var dir = Path.GetDirectoryName(_configFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(cfg, ConfigJsonOptions);
        await File.WriteAllTextAsync(_configFilePath, json, new UTF8Encoding(false));
        ProgressMessage = Strings.Format("Upd_MsgConfigSaved", _configFilePath);
    }

    [RelayCommand]
    private void OpenReleasePage(string? target)
    {
        var url = string.Equals(target, "mod", StringComparison.OrdinalIgnoreCase)
            ? ModReleaseUrl
            : (string.Equals(target, "launcher", StringComparison.OrdinalIgnoreCase)
                ? LauncherReleaseUrl
                : (!string.IsNullOrWhiteSpace(LauncherReleaseUrl) ? LauncherReleaseUrl : ModReleaseUrl));

        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // Non-fatal browser launch failure
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelOperation))]
    private void CancelOperation()
    {
        try
        {
            _activeOpCts?.Cancel();
        }
        catch
        {
            // Ignore already-disposed CTS
        }
    }

    [RelayCommand(CanExecute = nameof(CanRetryOperation))]
    private Task RetryLastAsync() => _lastFailedOperation switch
    {
        RetryOperationKind.CheckAll => CheckAllUpdatesAsync(),
        RetryOperationKind.CheckLauncher => CheckLauncherUpdateAsync(),
        RetryOperationKind.CheckMod => CheckModUpdateAsync(),
        RetryOperationKind.ApplyLauncher => DownloadAndApplyLauncherUpdateAsync(),
        RetryOperationKind.ApplyMod => ApplyModDeltaUpdateAsync(),
        _ => CheckAllUpdatesAsync()
    };

    [RelayCommand]
    private void DismissBanner()
    {
        IsBannerDismissed = true;
    }

    [RelayCommand]
    private void OpenUpdatesTab()
    {
        NavigateToUpdatesRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task CheckLauncherInternalAsync(CancellationToken ct)
    {
        var result = await _launcherUpdateService.CheckForUpdateAsync(
            LauncherRepoOwner,
            LauncherRepoName,
            LauncherLocalVersion,
            ct);

        _lastLauncherCheck = result;
        ApplyLauncherCheckResult(result);
    }

    private async Task CheckModInternalAsync(CancellationToken ct)
    {
        var targetGameDir = ResolveTargetGameDir();
        var result = await _modDeltaUpdateService.CheckForModDeltaAsync(
            ModRepoOwner,
            ModRepoName,
            targetGameDir,
            ModLocalVersion,
            ct);

        _lastModCheck = result;
        ApplyModCheckResult(result);
    }

    public string ResolveTargetGameDir()
    {
        if (!string.IsNullOrWhiteSpace(_context.Settings.GameDir))
        {
            return Path.GetFullPath(_context.Settings.GameDir.Trim());
        }

        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var leafName = Path.GetFileName(baseDir);
        if (string.Equals(leafName, "rFactor", StringComparison.OrdinalIgnoreCase))
        {
            return baseDir;
        }

        if (string.Equals(leafName, "rFChallenge99-02_v2", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(baseDir, "rFactor");
        }

        return Path.Combine(baseDir, "rFChallenge99-02_v2", "rFactor");
    }

    private void ApplyLauncherCheckResult(LauncherUpdateCheckResult result)
    {
        LauncherLatestTag = result.LatestVersion ?? "-";
        LauncherReleaseNotes = string.IsNullOrWhiteSpace(result.Release?.Body)
            ? Strings["Upd_MsgNoReleaseNotes"]
            : result.Release.Body;
        LauncherReleaseUrl = result.Release?.HtmlUrl ?? string.Empty;
        IsLauncherUpdateAvailable = result.Status == UpdateCheckStatus.UpdateAvailable;

        (LauncherStatusBadgeText, LauncherStatusBrush, LauncherStatusMessage) = FormatStatus(
            result.Status,
            result.LocalVersion,
            result.LatestVersion,
            result.Release,
            result.Message);

        if (result.Status == UpdateCheckStatus.UpdateAvailable)
        {
            IsBannerDismissed = false;
        }
        UpdateBannerState();
    }

    private void ApplyModCheckResult(ModDeltaCheckResult result)
    {
        ModLatestTag = result.LatestVersion ?? "-";
        ModReleaseNotes = string.IsNullOrWhiteSpace(result.Release?.Body)
            ? Strings["Upd_MsgNoReleaseNotes"]
            : result.Release.Body;
        ModReleaseUrl = result.Release?.HtmlUrl ?? string.Empty;
        var needsHudBundle = !_releaseClient.IsDryRun && IsHudMissingWithReleaseBundle(result.Release, ResolveTargetGameDir());
        IsModUpdateAvailable = result.Status == UpdateCheckStatus.UpdateAvailable || needsHudBundle;
        ModSkippedUnchangedCount = result.SkippedUnchangedCount;

        ModChangedFiles.Clear();
        foreach (var entry in result.ChangedFiles)
        {
            ModChangedFiles.Add(entry);
        }

        var effectiveStatus = needsHudBundle && result.Status == UpdateCheckStatus.UpToDate
            ? UpdateCheckStatus.UpdateAvailable
            : result.Status;

        if (result.Status == UpdateCheckStatus.UpdateAvailable)
        {
            ModDeltaSummaryText = Strings.Format(
                "Upd_MsgModDeltaReady",
                result.ChangedFiles.Count,
                FormatBytes(result.TotalDownloadBytes),
                result.SkippedUnchangedCount);
            if (needsHudBundle)
            {
                ModDeltaSummaryText += LocalizationService.Instance.IsTurkish
                    ? " (+ eksik HUD paketi otomatik kurulacak)"
                    : " (+ missing HUD bundle will be installed automatically)";
            }
        }
        else if (needsHudBundle)
        {
            ModDeltaSummaryText = LocalizationService.Instance.IsTurkish
                ? "Oyun dosyaları güncel ancak HUD paketi (hud\\_python\\pythonw.exe) eksik — ŞİMDİ GÜNCELLE ile otomatik kurulur."
                : "Game files are up to date, but the HUD bundle (hud\\_python\\pythonw.exe) is missing — click UPDATE NOW to install automatically.";
        }
        else if (result.Status == UpdateCheckStatus.UpToDate)
        {
            ModDeltaSummaryText = Strings.Format("Upd_MsgModUpToDate", result.SkippedUnchangedCount);
        }
        else
        {
            ModDeltaSummaryText = result.Message;
        }

        (ModStatusBadgeText, ModStatusBrush, ModStatusMessage) = FormatStatus(
            effectiveStatus,
            result.LocalVersion,
            result.LatestVersion,
            result.Release,
            effectiveStatus is UpdateCheckStatus.UpdateAvailable or UpdateCheckStatus.UpToDate
                ? ModDeltaSummaryText
                : result.Message);

        if (effectiveStatus == UpdateCheckStatus.UpdateAvailable)
        {
            IsBannerDismissed = false;
        }
        UpdateBannerState();
    }

    private static GitHubReleaseAsset? FindHudBundleAsset(GitHubReleaseInfo? release) =>
        release?.Assets.FirstOrDefault(a =>
            a.Name.StartsWith("HudBundle", StringComparison.OrdinalIgnoreCase) &&
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    private bool IsHudMissingWithReleaseBundle(GitHubReleaseInfo? release, string? gameDirOverride = null)
    {
        if (FindHudBundleAsset(release) is null)
        {
            return false;
        }

        var gameDir = string.IsNullOrWhiteSpace(gameDirOverride)
            ? _context.Settings.GameDir
            : gameDirOverride;
        if (string.IsNullOrWhiteSpace(gameDir))
        {
            return false;
        }

        return !_context.DiscoverHud(gameDir).IsAvailable;
    }

    private async Task DownloadAndInstallHudBundleAsync(
        GitHubReleaseAsset hudAsset,
        string gameDirInput,
        IProgress<UpdateProgress> progress,
        CancellationToken ct)
    {
        var gameDir = Path.GetFullPath(gameDirInput);
        var parentDir = Directory.GetParent(gameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))?.FullName ?? gameDir;
        var targetHudDir = Path.Combine(parentDir, "hud");
        var tempZip = Path.Combine(Path.GetTempPath(), $"Rf1HudBundle_{Guid.NewGuid():N}.zip");

        try
        {
            await _releaseClient.DownloadFileAsync(
                hudAsset.BrowserDownloadUrl,
                tempZip,
                progress,
                displayFileName: hudAsset.Name,
                fileIndex: 0,
                totalFiles: 1,
                ct: ct);

            Directory.CreateDirectory(targetHudDir);
            var fullTargetRoot = Path.GetFullPath(targetHudDir);

            using (var archive = ZipFile.OpenRead(tempZip))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    var rel = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (rel.StartsWith("hud/", StringComparison.OrdinalIgnoreCase))
                    {
                        rel = rel["hud/".Length..];
                    }

                    var destPath = Path.GetFullPath(Path.Combine(fullTargetRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destPath.StartsWith(fullTargetRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }

            _context.Settings.HudDirectory = fullTargetRoot;
            await _context.SaveSettingsAsync();
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
        }
    }

    private (string Badge, Brush Brush, string Message) FormatStatus(
        UpdateCheckStatus status,
        string localVersion,
        string? latestVersion,
        GitHubReleaseInfo? release,
        string rawMessage)
    {
        return status switch
        {
            UpdateCheckStatus.UpToDate => (
                Strings["Upd_StatusUpToDate"],
                BrushSuccess,
                string.IsNullOrWhiteSpace(rawMessage) ? Strings.Format("Upd_MsgUpToDate", localVersion) : rawMessage),
            UpdateCheckStatus.UpdateAvailable => (
                Strings["Upd_StatusAvailable"],
                BrushAccent,
                string.IsNullOrWhiteSpace(rawMessage) ? Strings.Format("Upd_MsgAvailable", latestVersion ?? "-", localVersion) : rawMessage),
            UpdateCheckStatus.Offline => (
                Strings["Upd_StatusOffline"],
                BrushWarning,
                Strings["Upd_MsgOffline"]),
            UpdateCheckStatus.RateLimited => (
                Strings["Upd_StatusRateLimited"],
                BrushWarning,
                Strings.Format(
                    "Upd_MsgRateLimited",
                    release?.RateLimitResetUtc is DateTimeOffset reset
                        ? $" ({reset.ToLocalTime():HH:mm:ss})"
                        : string.Empty)),
            _ => (
                Strings["Upd_StatusError"],
                BrushError,
                rawMessage)
        };
    }

    private void UpdateBannerState()
    {
        var anyUpdate = IsLauncherUpdateAvailable || IsModUpdateAvailable;
        IsBannerVisible = anyUpdate && !IsBannerDismissed;

        if (!IsBannerVisible)
        {
            BannerHeadline = string.Empty;
            BannerDetails = string.Empty;
            return;
        }

        BannerHeadline = Strings["Upd_BannerTitleAvailable"];
        var parts = new List<string>();
        if (IsLauncherUpdateAvailable)
        {
            parts.Add($"Launcher {LauncherLocalVersion} -> {LauncherLatestTag}");
        }
        if (IsModUpdateAvailable)
        {
            parts.Add($"Mod {ModLatestTag} ({ModChangedFiles.Count} file(s))");
        }
        BannerDetails = string.Join("  |  ", parts);
    }

    private IProgress<UpdateProgress> CreateProgressReporter() =>
        new Progress<UpdateProgress>(p =>
        {
            ProgressPercent = Math.Clamp(p.Percent, 0, 100);
            CurrentFileLabel = string.IsNullOrWhiteSpace(p.CurrentFile) ? "-" : p.CurrentFile;
            BytesProgressText = $"{FormatBytes(p.BytesReceived)} / {FormatBytes(p.TotalBytes)}";
            FilesProgressText = $"{p.FilesCompleted} / {p.TotalFiles}";
            TransferStatsText = FormatTransferStats(p.BytesPerSecond, p.EstimatedRemainingSeconds);
            ProgressMessage = p.Message;
        });

    private void ResetProgress(string message)
    {
        ProgressPercent = 0;
        CurrentFileLabel = "-";
        BytesProgressText = "0 B / 0 B";
        TransferStatsText = string.Empty;
        FilesProgressText = "0 / 0";
        ProgressMessage = message;
    }

    public static string FormatTransferStats(double bytesPerSecond, double? etaSeconds)
    {
        if (bytesPerSecond <= 1.0)
        {
            return string.Empty;
        }

        var speedText = $"{FormatBytes((long)bytesPerSecond)}/s";
        if (etaSeconds.HasValue && etaSeconds.Value >= 0 && !double.IsInfinity(etaSeconds.Value) && !double.IsNaN(etaSeconds.Value))
        {
            var ts = TimeSpan.FromSeconds(Math.Min(etaSeconds.Value, 99 * 3600));
            var etaText = ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
            return $"{speedText}  |  ETA {etaText}";
        }

        return speedText;
    }

    private CancellationTokenSource BeginOperation(CancellationToken externalCt)
    {
        _activeOpCts?.Dispose();
        var linked = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _activeOpCts = linked;
        return linked;
    }

    private void EndOperation(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_activeOpCts, cts))
        {
            _activeOpCts = null;
        }
        cts.Dispose();
        IsWorking = false;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Strings.Refresh();

        if (_lastLauncherCheck is not null)
        {
            ApplyLauncherCheckResult(_lastLauncherCheck);
        }
        else
        {
            LauncherStatusBadgeText = Strings["Upd_StatusNotChecked"];
            LauncherStatusMessage = Strings["Upd_StatusNotChecked"];
            LauncherReleaseNotes = Strings["Upd_MsgNoReleaseNotes"];
        }

        if (_lastModCheck is not null)
        {
            ApplyModCheckResult(_lastModCheck);
        }
        else
        {
            ModStatusBadgeText = Strings["Upd_StatusNotChecked"];
            ModStatusMessage = Strings["Upd_StatusNotChecked"];
            ModReleaseNotes = Strings["Upd_MsgNoReleaseNotes"];
        }
    }

    private void LoadConfigFromDisk()
    {
        if (!File.Exists(_configFilePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_configFilePath);
            var cfg = JsonSerializer.Deserialize<UpdaterConfig>(json, ConfigJsonOptions);
            if (cfg is null) return;

            if (!string.IsNullOrWhiteSpace(cfg.LauncherRepoOwner)) LauncherRepoOwner = cfg.LauncherRepoOwner;
            if (!string.IsNullOrWhiteSpace(cfg.LauncherRepoName)) LauncherRepoName = cfg.LauncherRepoName;
            if (!string.IsNullOrWhiteSpace(cfg.ModRepoOwner)) ModRepoOwner = cfg.ModRepoOwner;
            if (!string.IsNullOrWhiteSpace(cfg.ModRepoName)) ModRepoName = cfg.ModRepoName;
            if (!string.IsNullOrWhiteSpace(cfg.LocalModVersion)) ModLocalVersion = cfg.LocalModVersion;
            AutoCheckOnStartup = cfg.AutoCheckOnStartup;
        }
        catch
        {
            // Keep safe defaults if config is unreadable
        }
    }

    private static string ResolveAssemblyLauncherVersion()
    {
        var asm = typeof(UpdaterViewModel).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIdx = info.IndexOf('+');
            var clean = plusIdx > 0 ? info[..plusIdx] : info;
            return SemanticVersionComparer.NormalizeTag(clean);
        }

        var ver = asm.GetName().Version;
        return ver is not null ? $"v{ver.Major}.{ver.Minor}.{ver.Build}" : "v4.1.0";
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024L * 1024L) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _activeOpCts?.Cancel();
        _activeOpCts?.Dispose();
        if (_ownsReleaseClient)
        {
            _releaseClient.Dispose();
        }
    }
}
