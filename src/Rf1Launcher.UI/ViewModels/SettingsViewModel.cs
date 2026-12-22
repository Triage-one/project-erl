using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Rf1Launcher.Core.Profiles;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed record ProfilePresetOption(
    DriverProfilePreset Preset,
    string Label,
    string ShortSummary,
    string DetailedDescription,
    ConfigIniRecommendation ConfigRecommendation);

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private bool _isSavingSelf;

    public ObservableCollection<string> AvailableProfiles { get; } = new();
    public ObservableCollection<ProfilePresetOption> ProfilePresets { get; } = new();

    [ObservableProperty]
    private string _gameDir;

    [ObservableProperty]
    private string _vaultDir;

    [ObservableProperty]
    private string _hudDirectory;

    [ObservableProperty]
    private string _selectedProfile;

    [ObservableProperty]
    private string _newProfileDriverName = string.Empty;

    [ObservableProperty]
    private ProfilePresetOption? _selectedPreset;

    [ObservableProperty]
    private bool _applyPresetToConfigIni = true;

    [ObservableProperty]
    private bool _isNewProfileNameInvalid;

    [ObservableProperty]
    private string _newProfileNameError = string.Empty;

    [ObservableProperty]
    private string _selectedPresetSummary = string.Empty;

    [ObservableProperty]
    private string _selectedPresetDetails = string.Empty;

    [ObservableProperty]
    private string _selectedPresetConfigHint = string.Empty;

    [ObservableProperty]
    private string _detectedProfilesInfoText = string.Empty;

    [ObservableProperty]
    private string _profileOperationStatus = string.Empty;

    [ObservableProperty]
    private bool _profileOperationSuccess = true;

    [ObservableProperty]
    private bool _useFullProc;

    [ObservableProperty]
    private bool _useHighPrio;

    [ObservableProperty]
    private bool _terminateOnRuntimeViolation;

    [ObservableProperty]
    private bool _enableSuspiciousProcessScan;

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

    [ObservableProperty]
    private string _settingsStatus = string.Empty;

    public SettingsViewModel(LauncherContext context)
    {
        _context = context;
        _gameDir = context.Settings.GameDir;
        _vaultDir = context.Settings.VaultDir;
        _hudDirectory = context.Settings.HudDirectory;
        _selectedProfile = context.Settings.DriverProfile;
        _useFullProc = context.Settings.UseFullProc;
        _useHighPrio = context.Settings.UseHighPrio;
        _terminateOnRuntimeViolation = context.Settings.TerminateOnRuntimeViolation;
        _enableSuspiciousProcessScan = context.Settings.EnableSuspiciousProcessScan;
        _useTurkishGameTranslation = context.Settings.UseTurkishGameTranslation;
        _enableInGameHud = context.Settings.EnableInGameHud;
        _settingsStatus = _loc.Format("Set_SettingsFileLabel", LauncherSettingsStore.SettingsFilePath);

        PopulateProfilePresets(DriverProfilePreset.AlperenKisiDefaults);
        RefreshHudAndLanguageStatus();

        _context.SettingsChanged += (_, _) =>
        {
            if (_isSavingSelf)
            {
                return;
            }

            GameDir = _context.Settings.GameDir;
            VaultDir = _context.Settings.VaultDir;
            HudDirectory = _context.Settings.HudDirectory;
            SelectedProfile = _context.Settings.DriverProfile;
            UseTurkishGameTranslation = _context.Settings.UseTurkishGameTranslation;
            EnableInGameHud = _context.Settings.EnableInGameHud;
            RefreshProfiles();
            RefreshHudAndLanguageStatus();
        };

        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsBusy))
            {
                ConfigureHudCommand.NotifyCanExecuteChanged();
                LaunchRfConfigCommand.NotifyCanExecuteChanged();
                CreateProfileCommand.NotifyCanExecuteChanged();
                ImportPlrFileCommand.NotifyCanExecuteChanged();
                ImportProfileFolderCommand.NotifyCanExecuteChanged();
            }
        };

        _loc.LanguageChanged += (_, _) =>
        {
            SettingsStatus = _loc.Format("Set_SettingsFileLabel", LauncherSettingsStore.SettingsFilePath);
            PopulateProfilePresets(SelectedPreset?.Preset ?? DriverProfilePreset.AlperenKisiDefaults);
            RefreshProfiles();
            RefreshHudAndLanguageStatus();
        };
    }

    partial void OnGameDirChanged(string value) => RefreshHudAndLanguageStatus();
    partial void OnHudDirectoryChanged(string value) => RefreshHudAndLanguageStatus();

    partial void OnNewProfileDriverNameChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            IsNewProfileNameInvalid = false;
            NewProfileNameError = string.Empty;
        }
        else if (DriverProfileService.TryValidateDriverName(value, out _, out var err))
        {
            IsNewProfileNameInvalid = false;
            NewProfileNameError = string.Empty;
        }
        else
        {
            IsNewProfileNameInvalid = true;
            NewProfileNameError = err ?? _loc["Prof_EnterDriverName"];
        }

        CreateProfileCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedPresetChanged(ProfilePresetOption? value)
    {
        UpdateSelectedPresetDetails(value);
    }

    private void PopulateProfilePresets(DriverProfilePreset presetToSelect)
    {
        ProfilePresets.Clear();
        var descriptions = _context.ProfileService.GetPresetDescriptions();
        var useEnglish = _loc.IsEnglish;

        foreach (var info in descriptions)
        {
            var label = useEnglish ? info.DisplayNameEn : info.DisplayName;
            var shortSummary = useEnglish && !string.IsNullOrWhiteSpace(info.ShortSummaryEn)
                ? info.ShortSummaryEn
                : info.ShortSummary;
            var detailedDesc = useEnglish && !string.IsNullOrWhiteSpace(info.DetailedDescriptionEn)
                ? info.DetailedDescriptionEn
                : info.DetailedDescription;
            ProfilePresets.Add(new ProfilePresetOption(
                info.Preset,
                label,
                shortSummary,
                detailedDesc,
                info.ConfigRecommendation));
        }

        SelectedPreset = ProfilePresets.FirstOrDefault(p => p.Preset == presetToSelect)
            ?? ProfilePresets.FirstOrDefault(p => p.Preset == DriverProfilePreset.AlperenKisiDefaults)
            ?? ProfilePresets.FirstOrDefault();
        UpdateSelectedPresetDetails(SelectedPreset);
    }

    private void UpdateSelectedPresetDetails(ProfilePresetOption? option)
    {
        if (option is null)
        {
            SelectedPresetSummary = string.Empty;
            SelectedPresetDetails = string.Empty;
            SelectedPresetConfigHint = string.Empty;
            return;
        }

        SelectedPresetSummary = option.ShortSummary;
        SelectedPresetDetails = option.DetailedDescription;
        var rec = option.ConfigRecommendation;
        var notes = _loc.IsEnglish && !string.IsNullOrWhiteSpace(rec.NotesEn) ? rec.NotesEn : rec.Notes;
        SelectedPresetConfigHint = _loc.Format(
            "Prof_ConfigHintFormat",
            rec.ShaderLevel,
            rec.ObjDetail,
            rec.TexDetail,
            rec.Fsaa,
            notes);
    }

    public void RefreshHudAndLanguageStatus()
    {
        TurkishDictionaryPresent = _context.IsTurkishDictionaryPresent(GameDir);
        TurkishDictionaryStatusText = TurkishDictionaryPresent
            ? _loc["Home_TurkishDictFound"]
            : _loc["Home_TurkishDictMissing"];

        var hud = _context.DiscoverHud(GameDir, HudDirectory);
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

    [RelayCommand]
    public void RefreshProfiles()
    {
        var previous = SelectedProfile;
        AvailableProfiles.Clear();
        if (!Directory.Exists(GameDir))
        {
            DetectedProfilesInfoText = _loc["Prof_GameDirRequired"];
            return;
        }

        try
        {
            var summaries = _context.ProfileService.ListProfiles(GameDir);
            var validProfiles = summaries.Where(s => s.IsValid).Select(s => s.ProfileName).ToList();
            var invalidCount = summaries.Count - validProfiles.Count;

            foreach (var profile in validProfiles)
            {
                AvailableProfiles.Add(profile);
            }

            DetectedProfilesInfoText = validProfiles.Count switch
            {
                0 when invalidCount > 0 => _loc.Format("Prof_DetectedWithStubs", 0, invalidCount),
                0 => _loc["Prof_DetectedNone"],
                _ when invalidCount > 0 => _loc.Format("Prof_DetectedWithStubs", validProfiles.Count, invalidCount),
                _ => _loc.Format("Prof_DetectedValidCount", validProfiles.Count)
            };

            if (!string.IsNullOrWhiteSpace(previous) &&
                (!string.Equals(previous, "Player", StringComparison.OrdinalIgnoreCase) ||
                 AvailableProfiles.Count == 0 ||
                 AvailableProfiles.Any(p => string.Equals(p, previous, StringComparison.OrdinalIgnoreCase))))
            {
                SelectedProfile = previous;
            }
            else if (AvailableProfiles.Count > 0)
            {
                SelectedProfile = AvailableProfiles[0];
            }
        }
        catch (Exception ex)
        {
            SettingsStatus = _loc.Format("Status_RefreshFailed", ex.Message);
            DetectedProfilesInfoText = SettingsStatus;
        }
    }

    private bool CanManageProfiles() => !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanManageProfiles))]
    private async Task CreateProfileAsync()
    {
        var gameDir = (GameDir ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            ProfileOperationSuccess = false;
            ProfileOperationStatus = _loc["Prof_GameDirRequired"];
            _context.StatusMessage = ProfileOperationStatus;
            return;
        }

        if (!DriverProfileService.TryValidateDriverName(NewProfileDriverName, out var normalizedName, out var nameError))
        {
            IsNewProfileNameInvalid = true;
            NewProfileNameError = nameError ?? _loc["Prof_EnterDriverName"];
            ProfileOperationSuccess = false;
            ProfileOperationStatus = NewProfileNameError;
            _context.StatusMessage = ProfileOperationStatus;
            return;
        }

        var chosenPreset = SelectedPreset?.Preset ?? DriverProfilePreset.AlperenKisiDefaults;
        var chosenLabel = SelectedPreset?.Label ?? chosenPreset.ToString();

        try
        {
            DriverProfileResult result;
            try
            {
                result = _context.ProfileService.CreateProfile(gameDir, normalizedName, chosenPreset, overwrite: false);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                var confirm = MessageBox.Show(
                    _loc.Format("Prof_OverwriteMessage", normalizedName),
                    _loc["Prof_OverwriteTitle"],
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (confirm != MessageBoxResult.Yes)
                {
                    return;
                }

                result = _context.ProfileService.CreateProfile(gameDir, normalizedName, chosenPreset, overwrite: true);
            }

            var configWarned = false;
            if (ApplyPresetToConfigIni)
            {
                try
                {
                    _context.ProfileService.ApplyConfigIniRecommendation(gameDir, chosenPreset);
                }
                catch (UnauthorizedAccessException)
                {
                    configWarned = true;
                }
            }

            SelectedProfile = result.ProfileName;
            _context.Settings.GameDir = gameDir;
            _context.Settings.DriverProfile = result.ProfileName;
            _isSavingSelf = true;
            try
            {
                await _context.SaveSettingsAsync();
            }
            finally
            {
                _isSavingSelf = false;
            }

            NewProfileDriverName = string.Empty;
            RefreshProfiles();

            ProfileOperationSuccess = true;
            ProfileOperationStatus = configWarned
                ? _loc.Format("Prof_CreatedWithConfigWarn", result.ProfileName)
                : _loc.Format("Prof_CreatedSuccess", result.ProfileName, chosenLabel);
            _context.StatusMessage = ProfileOperationStatus;
        }
        catch (Exception ex)
        {
            ProfileOperationSuccess = false;
            ProfileOperationStatus = _loc.Format("Prof_OperationFailed", ex.Message);
            _context.StatusMessage = ProfileOperationStatus;
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageProfiles))]
    private async Task ImportPlrFileAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = _loc["Prof_ImportPlrTitle"],
            Filter = _loc["Prof_ImportPlrFilter"]
        };

        if (dlg.ShowDialog() == true)
        {
            await ImportProfileFromPathAsync(dlg.FileName);
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageProfiles))]
    private async Task ImportProfileFolderAsync()
    {
        var dlg = new OpenFolderDialog
        {
            Title = _loc["Prof_ImportFolderTitle"]
        };

        if (dlg.ShowDialog() == true)
        {
            await ImportProfileFromPathAsync(dlg.FolderName);
        }
    }

    private async Task ImportProfileFromPathAsync(string sourcePath)
    {
        var gameDir = (GameDir ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            ProfileOperationSuccess = false;
            ProfileOperationStatus = _loc["Prof_GameDirRequired"];
            _context.StatusMessage = ProfileOperationStatus;
            return;
        }

        try
        {
            DriverProfileResult result;
            try
            {
                result = _context.ProfileService.ImportExistingProfile(gameDir, sourcePath, targetProfileName: null, overwrite: false);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                var inferredName = ResolveImportedProfileDisplayName(sourcePath);

                var confirm = MessageBox.Show(
                    _loc.Format("Prof_OverwriteMessage", inferredName),
                    _loc["Prof_OverwriteTitle"],
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (confirm != MessageBoxResult.Yes)
                {
                    return;
                }

                result = _context.ProfileService.ImportExistingProfile(gameDir, sourcePath, targetProfileName: null, overwrite: true);
            }

            SelectedProfile = result.ProfileName;
            _context.Settings.GameDir = gameDir;
            _context.Settings.DriverProfile = result.ProfileName;
            _isSavingSelf = true;
            try
            {
                await _context.SaveSettingsAsync();
            }
            finally
            {
                _isSavingSelf = false;
            }

            RefreshProfiles();

            ProfileOperationSuccess = true;
            ProfileOperationStatus = _loc.Format("Prof_ImportedSuccess", result.ProfileName, result.WrittenFiles.Count);
            _context.StatusMessage = ProfileOperationStatus;
        }
        catch (Exception ex)
        {
            ProfileOperationSuccess = false;
            ProfileOperationStatus = _loc.Format("Prof_OperationFailed", ex.Message);
            _context.StatusMessage = ProfileOperationStatus;
        }
    }

    private static string ResolveImportedProfileDisplayName(string sourcePath)
    {
        if (File.Exists(sourcePath))
        {
            return Path.GetFileNameWithoutExtension(sourcePath);
        }

        var trimmedDir = sourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var folderName = Path.GetFileName(trimmedDir);
        if (!Directory.Exists(trimmedDir))
        {
            return folderName;
        }

        try
        {
            var plrFiles = Directory.EnumerateFiles(trimmedDir, "*.plr", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var matchingFolder = plrFiles.FirstOrDefault(
                f => string.Equals(Path.GetFileNameWithoutExtension(f), folderName, StringComparison.OrdinalIgnoreCase));
            if (matchingFolder is not null)
            {
                return Path.GetFileNameWithoutExtension(matchingFolder);
            }

            if (plrFiles.Count == 1)
            {
                return Path.GetFileNameWithoutExtension(plrFiles[0]);
            }
        }
        catch
        {
            // Fall back to folder name.
        }

        return folderName;
    }

    [RelayCommand]
    private void BrowseGameDir()
    {
        var dlg = new OpenFolderDialog { Title = _loc["Set_BrowseGameTitle"] };
        if (Directory.Exists(GameDir))
        {
            dlg.InitialDirectory = GameDir;
        }

        if (dlg.ShowDialog() == true)
        {
            GameDir = dlg.FolderName;
            RefreshProfiles();
            RefreshHudAndLanguageStatus();
        }
    }

    [RelayCommand]
    private void BrowseVaultDir()
    {
        var dlg = new OpenFolderDialog { Title = _loc["Set_BrowseVaultTitle"] };
        if (Directory.Exists(VaultDir))
        {
            dlg.InitialDirectory = VaultDir;
        }

        if (dlg.ShowDialog() == true)
        {
            VaultDir = dlg.FolderName;
        }
    }

    [RelayCommand]
    private void BrowseHudDir()
    {
        var dlg = new OpenFolderDialog { Title = _loc["Set_BrowseHudTitle"] };
        if (Directory.Exists(HudDirectory))
        {
            dlg.InitialDirectory = HudDirectory;
        }

        if (dlg.ShowDialog() == true)
        {
            HudDirectory = dlg.FolderName;
            RefreshHudAndLanguageStatus();
        }
    }

    private bool CanConfigureHud() => HudAvailable && !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanConfigureHud))]
    private void ConfigureHud()
    {
        try
        {
            _context.LaunchHudConfigurationWindow(GameDir, HudDirectory);
            _context.StatusMessage = _loc["Home_HudConfigLaunched"];
        }
        catch (Exception ex)
        {
            SettingsStatus = _loc.Format("Home_HudConfigFailed", ex.Message);
            _context.StatusMessage = SettingsStatus;
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        try
        {
            _context.Settings.GameDir = (GameDir ?? string.Empty).Trim();
            _context.Settings.VaultDir = (VaultDir ?? string.Empty).Trim();
            _context.Settings.HudDirectory = (HudDirectory ?? string.Empty).Trim();
            _context.Settings.DriverProfile = string.IsNullOrWhiteSpace(SelectedProfile) ? "Player" : SelectedProfile.Trim();
            _context.Settings.UseFullProc = UseFullProc;
            _context.Settings.UseHighPrio = UseHighPrio;
            _context.Settings.TerminateOnRuntimeViolation = TerminateOnRuntimeViolation;
            _context.Settings.EnableSuspiciousProcessScan = EnableSuspiciousProcessScan;
            _context.Settings.UseTurkishGameTranslation = UseTurkishGameTranslation;
            _context.Settings.EnableInGameHud = EnableInGameHud;

            _isSavingSelf = true;
            try
            {
                await _context.SaveSettingsAsync();
            }
            finally
            {
                _isSavingSelf = false;
            }
            SettingsStatus = _loc.Format("Set_SavedTo", LauncherSettingsStore.SettingsFilePath);
            _context.StatusMessage = _loc["Status_SettingsSaved"];
        }
        catch (Exception ex)
        {
            SettingsStatus = _loc.Format("Status_RefreshFailed", ex.Message);
            _context.StatusMessage = SettingsStatus;
        }
    }

    private bool CanLaunchRfConfig() => !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanLaunchRfConfig))]
    private void LaunchRfConfig()
    {
        try
        {
            using var proc = _context.ProcessLauncher.LaunchRfConfig((GameDir ?? string.Empty).Trim());
            _context.StatusMessage = _loc["Set_RfConfigLaunched"];
        }
        catch (Exception ex)
        {
            SettingsStatus = _loc.Format("Set_RfConfigFailed", ex.Message);
            _context.StatusMessage = SettingsStatus;
        }
    }
}
