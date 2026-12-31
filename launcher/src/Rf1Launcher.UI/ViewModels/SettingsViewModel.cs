using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Rf1Launcher.Core.Graphics;
using Rf1Launcher.Core.Profiles;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class LabeledIntOption : ObservableObject
{
    public int Value { get; }

    [ObservableProperty]
    private string _label;

    public LabeledIntOption(int value, string label)
    {
        Value = value;
        _label = label;
    }
}

public sealed partial class ControlBindingItemViewModel : ObservableObject
{
    public string IniKey { get; }
    public string ActionLabel { get; }
    public string GroupLabel { get; }

    [ObservableProperty] private int _deviceId;
    [ObservableProperty] private int _inputCode;
    [ObservableProperty] private string _displayValue;
    [ObservableProperty] private bool _isListening;

    public ControlBindingItemViewModel(
        string iniKey,
        string actionLabel,
        string groupLabel,
        int deviceId,
        int inputCode,
        string displayValue)
    {
        IniKey = iniKey;
        ActionLabel = actionLabel;
        GroupLabel = groupLabel;
        _deviceId = deviceId;
        _inputCode = inputCode;
        _displayValue = displayValue;
    }
}

public sealed record ProfilePresetOption(
    DriverProfilePreset Preset,
    string Label,
    string ShortSummary,
    string DetailedDescription,
    ConfigIniRecommendation ConfigRecommendation);

public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private readonly DisplayGraphicsSettingsService _displayGraphicsService = new();
    private readonly InPlaceGraphicsPresetService _inPlacePresetService = new();
    private readonly ControllerInputService _controllerInputService = new();
    private readonly ControllerBindingsService _controllerBindingsService = new();
    private readonly DispatcherTimer _controllerPollTimer;
    private HashSet<int> _buttonsHeldAtBindStart = new();
    private bool _isSavingSelf;
    private bool _isSyncingFromContext;
    private bool _isLoadingDisplayGraphics;
    private DateTime _suppressExternalReloadUntilUtc = DateTime.MinValue;
    private FileSystemWatcher? _configWatcher;
    private FileSystemWatcher? _plrWatcher;
    private string? _watchedConfigDir;
    private string? _watchedPlrDir;
    private int _externalReloadQueued;
    private bool _isSettingsTabActive;

    public ObservableCollection<string> AvailableProfiles { get; } = new();
    public ObservableCollection<ProfilePresetOption> ProfilePresets { get; } = new();

    // Display & Graphics Dropdown Options
    public ObservableCollection<LabeledIntOption> ShaderLevelOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> FsaaOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> RefreshRateOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> Detail4Options { get; } = new();
    public ObservableCollection<LabeledIntOption> TextureFilterOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> SpecialFxOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> ShadowsOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> ShadowBlurOptions { get; } = new();
    public ObservableCollection<LabeledIntOption> RearviewOptions { get; } = new();

    // Difficulty & Driving Assists Options (.plr)
    public ObservableCollection<LabeledIntOption> Assist3LevelOptions { get; } = new(); // 0=Off, 1=Low, 2=High
    public ObservableCollection<LabeledIntOption> Assist4LevelOptions { get; } = new(); // 0=Off, 1=Low, 2=Med, 3=High
    public ObservableCollection<LabeledIntOption> ShiftModeOptions { get; } = new();

    [ObservableProperty] private int _diffTractionControl;
    [ObservableProperty] private int _diffAntilockBrakes;
    [ObservableProperty] private int _diffStabilityControl;
    [ObservableProperty] private int _diffSteeringHelp;
    [ObservableProperty] private int _diffBrakeHelp;
    [ObservableProperty] private int _diffShiftMode;
    [ObservableProperty] private bool _diffOppositeLock;
    [ObservableProperty] private bool _diffSpinRecovery;
    [ObservableProperty] private bool _diffAutoClutch = true;
    [ObservableProperty] private bool _diffAutoPit;
    [ObservableProperty] private bool _diffInvulnerability;
    [ObservableProperty] private double _diffAiStrength = 95;
    [ObservableProperty] private double _diffDamageMultiplier = 50;

    // Display (Config.ini) Properties
    [ObservableProperty] private bool _configIniExists;
    [ObservableProperty] private bool _displayWindowedMode;
    [ObservableProperty] private bool _displayVSync;
    [ObservableProperty] private bool _displayWidescreenUi = true;
    [ObservableProperty] private int _displayShaderLevel = 3;
    [ObservableProperty] private bool _showDx7Warning;
    [ObservableProperty] private int _displayFsaa;
    [ObservableProperty] private int _displayVideoRefresh;
    [ObservableProperty] private string _displayVideoModeText = "-";

    // In-Game Graphics (.plr) Properties
    [ObservableProperty] private bool _plrGraphicsExists;
    [ObservableProperty] private int _plrTrackDetail = 2;
    [ObservableProperty] private int _plrPlayerDetail = 2;
    [ObservableProperty] private int _plrOpponentDetail = 2;
    [ObservableProperty] private int _plrTextureDetail = 2;
    [ObservableProperty] private int _plrTextureFilter = 1;
    [ObservableProperty] private int _plrSpecialFx = 2;
    [ObservableProperty] private int _plrShadows = 2;
    [ObservableProperty] private int _plrShadowBlur = 1;
    [ObservableProperty] private int _plrRearview = 1;
    [ObservableProperty] private string _plrMaxVisibleVehiclesText = "16";
    [ObservableProperty] private string _plrVerticalFovText = "34";
    [ObservableProperty] private string _plrMaxFramerateText = "0";
    [ObservableProperty] private string _displayGraphicsSyncStatus = string.Empty;

    // Live Controller Input Telemetry (Kontroller Category)
    public ObservableCollection<ControllerDeviceInfo> ControllerDevices { get; } = new();
    public ObservableCollection<LabeledIntOption> AxisChoiceOptions { get; } = new()
    {
        new(0, "Axis X"),
        new(1, "Axis Y"),
        new(2, "Axis Z"),
        new(3, "Axis R (Rz)"),
        new(4, "Axis U (Slider 0)"),
        new(5, "Axis V (Slider 1)")
    };

    [ObservableProperty] private ControllerDeviceInfo? _selectedControllerDevice;
    [ObservableProperty] private bool _isControllerConnected;
    [ObservableProperty] private bool _isWinMmControllerSelected;
    [ObservableProperty] private string _controllerStatusText = string.Empty;
    [ObservableProperty] private double _steeringLeftPercent;
    [ObservableProperty] private double _steeringRightPercent;
    [ObservableProperty] private double _steeringWheelAngle;
    [ObservableProperty] private string _steeringDisplayText = "0%";
    [ObservableProperty] private double _throttlePercent;
    [ObservableProperty] private string _throttleDisplayText = "0%";
    [ObservableProperty] private double _brakePercent;
    [ObservableProperty] private string _brakeDisplayText = "0%";
    [ObservableProperty] private double _clutchPercent;
    [ObservableProperty] private string _clutchDisplayText = "0%";
    [ObservableProperty] private string _rawAxesDisplayText = "X: 50% | Y: 50% | Z: 50% | R: 50% | U: 50% | V: 50%";
    [ObservableProperty] private string _pressedButtonsDisplayText = string.Empty;

    [ObservableProperty] private int _mapSteeringAxis = 0;
    [ObservableProperty] private int _mapThrottleAxis = 1;
    [ObservableProperty] private int _mapBrakeAxis = 2;
    [ObservableProperty] private int _mapClutchAxis = 3;
    [ObservableProperty] private bool _invertSteeringAxis;
    [ObservableProperty] private bool _invertThrottleAxis = true;
    [ObservableProperty] private bool _invertBrakeAxis = true;
    [ObservableProperty] private bool _invertClutchAxis = true;

    // Controller.ini Key & Button Bindings
    public ObservableCollection<ControlBindingItemViewModel> ControlBindings { get; } = new();
    [ObservableProperty] private bool _controllerIniExists;
    [ObservableProperty] private string _bindingsStatusText = string.Empty;
    [ObservableProperty] private ControlBindingItemViewModel? _listeningBinding;
    public bool IsListeningForBinding => ListeningBinding is not null;

    // Controller.ini Sensitivity & Deadzone Properties (0..100% for UI sliders)
    [ObservableProperty] private double _sensSpeedSensitiveSteering = 20;
    [ObservableProperty] private string _sensSteeringWheelRangeText = "270";
    [ObservableProperty] private double _sensKeyboardSteering = 20;
    [ObservableProperty] private double _sensKeyboardThrottle = 50;
    [ObservableProperty] private double _sensKeyboardBrake = 50;
    [ObservableProperty] private double _sensKeyboardClutch = 20;
    [ObservableProperty] private double _sensAxisX = 50;
    [ObservableProperty] private double _deadAxisX;
    [ObservableProperty] private double _sensAxisY = 50;
    [ObservableProperty] private double _deadAxisY;
    [ObservableProperty] private double _sensAxisZ = 50;
    [ObservableProperty] private double _deadAxisZ;
    [ObservableProperty] private double _sensAxisRz = 50;
    [ObservableProperty] private double _deadAxisRz;

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [ObservableProperty]
    private int _selectedCategoryIndex;

    public bool IsAdminMode => _context.Settings.IsAdminMode;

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
        _gameDir = context.Settings.GameDir ?? string.Empty;
        _vaultDir = context.Settings.VaultDir ?? string.Empty;
        _hudDirectory = context.Settings.HudDirectory ?? string.Empty;
        _selectedProfile = context.Settings.DriverProfile ?? string.Empty;
        _useFullProc = context.Settings.UseFullProc;
        _useHighPrio = context.Settings.UseHighPrio;
        _terminateOnRuntimeViolation = context.Settings.TerminateOnRuntimeViolation;
        _enableSuspiciousProcessScan = context.Settings.EnableSuspiciousProcessScan;
        _useTurkishGameTranslation = context.Settings.UseTurkishGameTranslation;
        _enableInGameHud = context.Settings.EnableInGameHud;
        _settingsStatus = _loc.Format("Set_SettingsFileLabel", LauncherSettingsStore.SettingsFilePath);

        PopulateProfilePresets(DriverProfilePreset.AlperenKisiDefaults);
        PopulateDisplayGraphicsOptions();
        RefreshHudAndLanguageStatus();
        ReloadDisplayAndGraphics(isExternalTrigger: false);

        _controllerPollTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _controllerPollTimer.Tick += (_, _) => PollSelectedController();
        _controllerStatusText = _loc["Set_CtrlNoDevice"];
        _pressedButtonsDisplayText = _loc["Set_CtrlNoButtons"];
        ReloadControlBindings(isExternalTrigger: false);

        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsGameRunning))
            {
                UpdateControllerPollTimerState();
                SetFileWatchersPaused(_context.IsGameRunning);
            }
        };

        _context.SettingsChanged += (_, _) =>
        {
            if (_isSavingSelf)
            {
                return;
            }

            _isSyncingFromContext = true;
            try
            {
                GameDir = _context.Settings.GameDir ?? string.Empty;
                VaultDir = _context.Settings.VaultDir ?? string.Empty;
                HudDirectory = _context.Settings.HudDirectory ?? string.Empty;
                SelectedProfile = _context.Settings.DriverProfile ?? string.Empty;
                UseTurkishGameTranslation = _context.Settings.UseTurkishGameTranslation;
                EnableInGameHud = _context.Settings.EnableInGameHud;
                RefreshProfiles();
                RefreshHudAndLanguageStatus();
                ReloadDisplayAndGraphics(isExternalTrigger: false);
            }
            finally
            {
                _isSyncingFromContext = false;
            }
        };

        _context.IntegrityUpdated += (_, _) =>
        {
            // Also re-sync Config.ini and .plr right after rFactor.exe exits.
            ReloadDisplayAndGraphics(isExternalTrigger: false);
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
            PopulateDisplayGraphicsOptions();
            RefreshProfiles();
            RefreshHudAndLanguageStatus();
            ReloadControlBindings(isExternalTrigger: false);
        };
    }

    partial void OnGameDirChanged(string value)
    {
        RefreshHudAndLanguageStatus();
        ReloadDisplayAndGraphics(isExternalTrigger: false);
        ReloadControlBindings(isExternalTrigger: false);
    }

    partial void OnSelectedProfileChanged(string value)
    {
        ReloadDisplayAndGraphics(isExternalTrigger: false);
        ReloadControlBindings(isExternalTrigger: false);

        if (_isSyncingFromContext || _isSavingSelf || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (AvailableProfiles.Any(p => string.Equals(p, value, StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(_context.Settings.DriverProfile, value, StringComparison.OrdinalIgnoreCase))
        {
            _context.Settings.DriverProfile = value;
            _ = PersistSelectedProfileAsync();
        }
    }

    private async Task PersistSelectedProfileAsync()
    {
        _isSavingSelf = true;
        try
        {
            await _context.SaveSettingsAsync();
        }
        catch
        {
            // Non-fatal: in-memory selection is still active for Main Menu refresh
        }
        finally
        {
            _isSavingSelf = false;
        }
    }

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

    partial void OnSelectedCategoryIndexChanged(int value)
    {
        if (value == 1 || value == 3)
        {
            ReloadDisplayAndGraphics(isExternalTrigger: false);
        }
        else if (value == LauncherContext.ProfileSettingsCategoryIndex)
        {
            RefreshProfiles();
        }

        if (value == 2)
        {
            ScanControllers();
            ReloadControlBindings(isExternalTrigger: false);
        }

        UpdateControllerPollTimerState();
    }

    public void SetSettingsTabActive(bool isActive)
    {
        if (_isSettingsTabActive == isActive)
        {
            return;
        }

        _isSettingsTabActive = isActive;
        if (isActive && SelectedCategoryIndex == 2 && !_context.IsGameRunning)
        {
            ScanControllers();
            ReloadControlBindings(isExternalTrigger: false);
        }

        UpdateControllerPollTimerState();
    }

    private void UpdateControllerPollTimerState()
    {
        if (_isSettingsTabActive && SelectedCategoryIndex == 2 && !_context.IsGameRunning)
        {
            if (!_controllerPollTimer.IsEnabled)
            {
                _controllerPollTimer.Start();
            }
        }
        else
        {
            CancelBindListening();
            if (_controllerPollTimer.IsEnabled)
            {
                _controllerPollTimer.Stop();
            }
        }
    }

    private void SetFileWatchersPaused(bool paused)
    {
        try
        {
            if (_configWatcher is not null)
            {
                _configWatcher.EnableRaisingEvents = !paused;
            }
        }
        catch
        {
            // Non-fatal
        }

        try
        {
            if (_plrWatcher is not null)
            {
                _plrWatcher.EnableRaisingEvents = !paused;
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    [RelayCommand]
    private void SelectCategory(string? indexStr)
    {
        if (int.TryParse(indexStr, out var idx))
        {
            SelectedCategoryIndex = idx;
        }
    }

    partial void OnSelectedControllerDeviceChanged(ControllerDeviceInfo? value)
    {
        IsWinMmControllerSelected = value is not null && value.Backend == ControllerBackend.WinMm;
        if (value is null)
        {
            IsControllerConnected = false;
            ControllerStatusText = _loc["Set_CtrlNoDevice"];
        }
        else
        {
            PollSelectedController();
        }
    }

    [RelayCommand]
    private void ScanControllers()
    {
        var previousId = SelectedControllerDevice?.Id;
        var found = _controllerInputService.EnumerateDevices();

        ControllerDevices.Clear();
        foreach (var dev in found)
        {
            ControllerDevices.Add(dev);
        }

        SelectedControllerDevice = ControllerDevices.FirstOrDefault(d => d.Id == previousId)
            ?? ControllerDevices.FirstOrDefault();

        if (SelectedControllerDevice is null)
        {
            IsControllerConnected = false;
            IsWinMmControllerSelected = false;
            ControllerStatusText = _loc["Set_CtrlNoDevice"];
            SteeringLeftPercent = 0;
            SteeringRightPercent = 0;
            SteeringWheelAngle = 0;
            SteeringDisplayText = "0%";
            ThrottlePercent = 0;
            ThrottleDisplayText = "0%";
            BrakePercent = 0;
            BrakeDisplayText = "0%";
            ClutchPercent = 0;
            ClutchDisplayText = "0%";
            PressedButtonsDisplayText = _loc["Set_CtrlNoButtons"];
        }
        else
        {
            PollSelectedController();
        }
    }

    private void PollSelectedController()
    {
        if (SelectedCategoryIndex != 2)
        {
            _controllerPollTimer.Stop();
            return;
        }

        if (SelectedControllerDevice is null)
        {
            return;
        }

        var mapping = new WinMmAxisMapping(
            SteeringAxis: MapSteeringAxis,
            ThrottleAxis: MapThrottleAxis,
            BrakeAxis: MapBrakeAxis,
            ClutchAxis: MapClutchAxis,
            InvertSteering: InvertSteeringAxis,
            InvertThrottle: InvertThrottleAxis,
            InvertBrake: InvertBrakeAxis,
            InvertClutch: InvertClutchAxis);

        var snap = _controllerInputService.ReadSnapshot(SelectedControllerDevice, mapping);
        IsControllerConnected = snap.Connected;
        if (!snap.Connected)
        {
            ControllerStatusText = _loc["Set_CtrlNoDevice"];
            return;
        }

        ControllerStatusText = _loc.Format("Set_CtrlConnected", snap.DeviceName);

        var steerPct = Math.Round(snap.Steering * 100.0);
        SteeringLeftPercent = snap.Steering < 0 ? Math.Abs(snap.Steering) * 100.0 : 0.0;
        SteeringRightPercent = snap.Steering > 0 ? snap.Steering * 100.0 : 0.0;
        SteeringWheelAngle = snap.Steering * 135.0;
        SteeringDisplayText = steerPct > 0 ? $"+{steerPct:0}%" : $"{steerPct:0}%";

        ThrottlePercent = snap.Throttle * 100.0;
        ThrottleDisplayText = $"{Math.Round(ThrottlePercent):0}%";

        BrakePercent = snap.Brake * 100.0;
        BrakeDisplayText = $"{Math.Round(BrakePercent):0}%";

        ClutchPercent = snap.Clutch * 100.0;
        ClutchDisplayText = $"{Math.Round(ClutchPercent):0}%";

        if (snap.RawAxes.Length >= 6)
        {
            RawAxesDisplayText = string.Format(
                CultureInfo.InvariantCulture,
                "X: {0:0}%  |  Y: {1:0}%  |  Z: {2:0}%  |  R: {3:0}%  |  U: {4:0}%  |  V: {5:0}%",
                snap.RawAxes[0] * 100.0,
                snap.RawAxes[1] * 100.0,
                snap.RawAxes[2] * 100.0,
                snap.RawAxes[3] * 100.0,
                snap.RawAxes[4] * 100.0,
                snap.RawAxes[5] * 100.0);
        }

        PressedButtonsDisplayText = snap.PressedButtons.Count == 0
            ? _loc["Set_CtrlNoButtons"]
            : string.Join(", ", snap.PressedButtons.Select(b => $"B{b}"));

        // If waiting for a key/button bind, capture the first newly pressed controller button.
        if (ListeningBinding is not null && snap.PressedButtons.Count > 0)
        {
            var newBtn = snap.PressedButtons.FirstOrDefault(b => !_buttonsHeldAtBindStart.Contains(b));
            if (newBtn > 0)
            {
                var rfCode = 12 + (newBtn - 1);
                CommitCapturedBinding(ListeningBinding, deviceId: 1, inputCode: rfCode);
            }
        }
    }

    [RelayCommand]
    public void ReloadControlBindings(bool isExternalTrigger = false)
    {
        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            var (exists, _, entries) = _controllerBindingsService.ReadBindings(gameDir, profile);

            ControllerIniExists = exists;
            ControlBindings.Clear();
            var en = _loc.IsEnglish;

            foreach (var e in entries)
            {
                var label = en ? e.LabelEn : e.LabelTr;
                var group = en ? e.GroupEn : e.GroupTr;
                var display = ControllerBindingsService.FormatBinding(e.DeviceId, e.InputCode, en);
                ControlBindings.Add(new ControlBindingItemViewModel(
                    e.IniKey, label, group, e.DeviceId, e.InputCode, display));
            }

            if (!exists)
            {
                BindingsStatusText = _loc["Set_CtrlNoIniWarning"];
            }
            else if (isExternalTrigger)
            {
                BindingsStatusText = _loc.Format("Set_CtrlBindingsSynced", DateTime.Now);
            }

            var sens = _controllerBindingsService.ReadSensitivity(gameDir, profile);
            SensSpeedSensitiveSteering = Math.Round(sens.SpeedSensitiveSteering * 100.0);
            SensSteeringWheelRangeText = sens.SteeringWheelRange.ToString(CultureInfo.InvariantCulture);
            SensKeyboardSteering = Math.Round(sens.KeyboardSteering * 100.0);
            SensKeyboardThrottle = Math.Round(sens.KeyboardThrottle * 100.0);
            SensKeyboardBrake = Math.Round(sens.KeyboardBrake * 100.0);
            SensKeyboardClutch = Math.Round(sens.KeyboardClutch * 100.0);
            SensAxisX = Math.Round(sens.AxisXSensitivity * 100.0);
            DeadAxisX = Math.Round(sens.AxisXDeadZone * 100.0);
            SensAxisY = Math.Round(sens.AxisYSensitivity * 100.0);
            DeadAxisY = Math.Round(sens.AxisYDeadZone * 100.0);
            SensAxisZ = Math.Round(sens.AxisZSensitivity * 100.0);
            DeadAxisZ = Math.Round(sens.AxisZDeadZone * 100.0);
            SensAxisRz = Math.Round(sens.AxisRzSensitivity * 100.0);
            DeadAxisRz = Math.Round(sens.AxisRzDeadZone * 100.0);
        }
        catch (Exception ex)
        {
            BindingsStatusText = _loc.Format("Status_RefreshFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void ApplyControllerSensitivity()
    {
        if (!ControllerIniExists)
        {
            return;
        }

        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            var wheelRange = int.TryParse(SensSteeringWheelRangeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var deg)
                ? Math.Clamp(deg, 90, 1080)
                : 270;

            var model = new ControllerSensitivitySettings(
                IniExists: true,
                SpeedSensitiveSteering: SensSpeedSensitiveSteering / 100.0,
                SteeringWheelRange: wheelRange,
                KeyboardSteering: SensKeyboardSteering / 100.0,
                KeyboardThrottle: SensKeyboardThrottle / 100.0,
                KeyboardBrake: SensKeyboardBrake / 100.0,
                KeyboardClutch: SensKeyboardClutch / 100.0,
                AxisXSensitivity: SensAxisX / 100.0,
                AxisXDeadZone: DeadAxisX / 100.0,
                AxisYSensitivity: SensAxisY / 100.0,
                AxisYDeadZone: DeadAxisY / 100.0,
                AxisZSensitivity: SensAxisZ / 100.0,
                AxisZDeadZone: DeadAxisZ / 100.0,
                AxisRzSensitivity: SensAxisRz / 100.0,
                AxisRzDeadZone: DeadAxisRz / 100.0);

            _suppressExternalReloadUntilUtc = DateTime.UtcNow.AddSeconds(1.5);
            _controllerBindingsService.WriteSensitivity(gameDir, profile, model);
            BindingsStatusText = _loc.Format("Set_CtrlSensSaved", DateTime.Now);
            _context.StatusMessage = BindingsStatusText;
        }
        catch (Exception ex)
        {
            BindingsStatusText = _loc.Format("Status_RefreshFailed", ex.Message);
            _context.StatusMessage = BindingsStatusText;
        }
    }

    [RelayCommand]
    private void StartBindControl(ControlBindingItemViewModel? item)
    {
        if (item is null || !ControllerIniExists)
        {
            return;
        }

        CancelBindListening();
        ListeningBinding = item;
        item.IsListening = true;
        item.DisplayValue = _loc["Set_CtrlListening"];
        BindingsStatusText = _loc["Set_CtrlListening"];

        // Snapshot currently held controller buttons so only a fresh press triggers binding.
        _buttonsHeldAtBindStart = new HashSet<int>();
        if (SelectedControllerDevice is not null)
        {
            var snap = _controllerInputService.ReadSnapshot(SelectedControllerDevice);
            if (snap.Connected)
            {
                foreach (var b in snap.PressedButtons)
                {
                    _buttonsHeldAtBindStart.Add(b);
                }
            }
        }

        OnPropertyChanged(nameof(IsListeningForBinding));
    }

    [RelayCommand]
    private void ClearBindControl(ControlBindingItemViewModel? item)
    {
        if (item is null || !ControllerIniExists)
        {
            return;
        }

        if (ListeningBinding == item)
        {
            CancelBindListening();
        }

        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            _suppressExternalReloadUntilUtc = DateTime.UtcNow.AddSeconds(1.5);
            _controllerBindingsService.UpdateBinding(gameDir, profile, item.IniKey, 0, 89);

            item.DeviceId = 0;
            item.InputCode = 89;
            item.DisplayValue = ControllerBindingsService.FormatBinding(0, 89, _loc.IsEnglish);
            BindingsStatusText = _loc.Format("Set_CtrlBindingCleared", item.ActionLabel);
            _context.StatusMessage = BindingsStatusText;
        }
        catch (Exception ex)
        {
            BindingsStatusText = _loc.Format("Status_RefreshFailed", ex.Message);
        }
    }

    public bool TryHandleKeyCapture(Key wpfKey)
    {
        if (ListeningBinding is null)
        {
            return false;
        }

        var actualKey = wpfKey == Key.System ? Key.LeftAlt : wpfKey;
        if (actualKey == Key.Escape)
        {
            CancelBindListening();
            return true;
        }

        var dik = ConvertWpfKeyToDirectInputCode(actualKey);
        if (dik <= 0)
        {
            return true;
        }

        CommitCapturedBinding(ListeningBinding, deviceId: 0, inputCode: dik);
        return true;
    }

    private void CommitCapturedBinding(ControlBindingItemViewModel item, int deviceId, int inputCode)
    {
        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            _suppressExternalReloadUntilUtc = DateTime.UtcNow.AddSeconds(1.5);
            _controllerBindingsService.UpdateBinding(gameDir, profile, item.IniKey, deviceId, inputCode);

            item.DeviceId = deviceId;
            item.InputCode = inputCode;
            item.IsListening = false;
            item.DisplayValue = ControllerBindingsService.FormatBinding(deviceId, inputCode, _loc.IsEnglish);
            ListeningBinding = null;
            OnPropertyChanged(nameof(IsListeningForBinding));

            BindingsStatusText = _loc.Format("Set_CtrlBindingSaved", item.ActionLabel, item.DisplayValue);
            _context.StatusMessage = BindingsStatusText;
        }
        catch (Exception ex)
        {
            CancelBindListening();
            BindingsStatusText = _loc.Format("Status_RefreshFailed", ex.Message);
        }
    }

    private void CancelBindListening()
    {
        if (ListeningBinding is null)
        {
            return;
        }

        var item = ListeningBinding;
        item.IsListening = false;
        item.DisplayValue = ControllerBindingsService.FormatBinding(item.DeviceId, item.InputCode, _loc.IsEnglish);
        ListeningBinding = null;
        OnPropertyChanged(nameof(IsListeningForBinding));
    }

    private static int ConvertWpfKeyToDirectInputCode(Key key)
    {
        // Extended keys in DirectInput add 0x80 (128) to the base scan code.
        return key switch
        {
            Key.Up => 200,
            Key.Down => 208,
            Key.Left => 203,
            Key.Right => 205,
            Key.Home => 199,
            Key.End => 207,
            Key.PageUp => 201,
            Key.PageDown => 209,
            Key.Insert => 210,
            Key.Delete => 211,
            Key.RightCtrl => 157,
            Key.RightAlt => 184,
            Key.Divide => 181,
            _ => (int)(MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 0) & 0xFF)
        };
    }

    private void PopulateDisplayGraphicsOptions()
    {
        var en = _loc.IsEnglish;

        ReplaceOptions(ShaderLevelOptions,
        [
            new(0, en ? "Auto (0)" : "Otomatik (0)"),
            new(2, "DirectX 8 (ShaderLevel=2)"),
            new(3, "DirectX 9 (ShaderLevel=3)")
        ]);

        ReplaceOptions(FsaaOptions,
        [
            new(0, en ? "Off (0)" : "Kapalı (0)"),
            new(32, en ? "Level 1 (2x)" : "Seviye 1 (2x)"),
            new(33, en ? "Level 2 (4x)" : "Seviye 2 (4x)"),
            new(34, en ? "Level 3 (8x)" : "Seviye 3 (8x)"),
            new(35, en ? "Level 4" : "Seviye 4"),
            new(36, en ? "Level 5" : "Seviye 5"),
            new(37, en ? "Level 6" : "Seviye 6")
        ]);

        ReplaceOptions(RefreshRateOptions,
        [
            new(0, en ? "Auto (0)" : "Otomatik (0)"),
            new(60, "60 Hz"),
            new(75, "75 Hz"),
            new(100, "100 Hz"),
            new(120, "120 Hz"),
            new(144, "144 Hz"),
            new(165, "165 Hz"),
            new(240, "240 Hz")
        ]);

        ReplaceOptions(Detail4Options,
        [
            new(0, en ? "Low" : "Düşük"),
            new(1, en ? "Medium" : "Orta"),
            new(2, en ? "High" : "Yüksek"),
            new(3, en ? "Full" : "Tam")
        ]);

        ReplaceOptions(TextureFilterOptions,
        [
            new(0, "Bilinear"),
            new(1, "Trilinear"),
            new(2, "2x Anisotropic"),
            new(3, "4x Anisotropic"),
            new(4, "8x Anisotropic"),
            new(5, "16x Anisotropic")
        ]);

        ReplaceOptions(SpecialFxOptions,
        [
            new(0, en ? "Low" : "Düşük"),
            new(1, en ? "Medium" : "Orta"),
            new(2, en ? "High (RFE Min)" : "Yüksek (RFE Min)"),
            new(3, en ? "Full" : "Tam"),
            new(4, en ? "Max" : "Maksimum")
        ]);

        ReplaceOptions(ShadowsOptions,
        [
            new(0, en ? "Off" : "Kapalı"),
            new(1, en ? "Low" : "Düşük"),
            new(2, en ? "Medium" : "Orta"),
            new(3, en ? "High" : "Yüksek"),
            new(4, en ? "Max" : "Maksimum")
        ]);

        ReplaceOptions(ShadowBlurOptions,
        [
            new(0, en ? "Off" : "Kapalı"),
            new(1, en ? "Fast" : "Hızlı"),
            new(2, en ? "Quality" : "Kaliteli"),
            new(3, en ? "Max" : "Maksimum")
        ]);

        ReplaceOptions(RearviewOptions,
        [
            new(0, en ? "Off" : "Kapalı"),
            new(1, en ? "Center & Side" : "Orta + Yan"),
            new(2, en ? "Center Only" : "Sadece Orta"),
            new(3, en ? "Side Only" : "Sadece Yan")
        ]);

        ReplaceOptions(Assist3LevelOptions,
        [
            new(0, en ? "Off" : "Kapalı"),
            new(1, en ? "Low" : "Düşük"),
            new(2, en ? "High" : "Yüksek")
        ]);

        ReplaceOptions(Assist4LevelOptions,
        [
            new(0, en ? "Off" : "Kapalı"),
            new(1, en ? "Low" : "Düşük"),
            new(2, en ? "Medium" : "Orta"),
            new(3, en ? "High / Full" : "Yüksek / Tam")
        ]);

        ReplaceOptions(ShiftModeOptions,
        [
            new(0, en ? "Manual" : "Manuel"),
            new(1, en ? "Auto Upshift" : "Otomatik Vites Yükseltme"),
            new(2, en ? "Auto Downshift" : "Otomatik Vites Düşürme"),
            new(3, en ? "Full Automatic" : "Tam Otomatik")
        ]);
    }

    private static void ReplaceOptions(ObservableCollection<LabeledIntOption> target, IEnumerable<LabeledIntOption> items)
    {
        var list = items as IReadOnlyList<LabeledIntOption> ?? items.ToList();
        if (target.Count == list.Count)
        {
            var sameValues = true;
            for (var i = 0; i < list.Count; i++)
            {
                if (target[i].Value != list[i].Value)
                {
                    sameValues = false;
                    break;
                }
            }

            if (sameValues)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    target[i].Label = list[i].Label;
                }

                return;
            }
        }

        target.Clear();
        foreach (var item in list)
        {
            target.Add(item);
        }
    }

    private void EnsureDisplayGraphicsWatchers(string gameDir, string profileName)
    {
        var normalizedGameDir = string.IsNullOrWhiteSpace(gameDir) ? string.Empty : gameDir.Trim();
        if (!string.Equals(_watchedConfigDir, normalizedGameDir, StringComparison.OrdinalIgnoreCase))
        {
            _configWatcher?.Dispose();
            _configWatcher = null;
            _watchedConfigDir = null;

            if (!string.IsNullOrWhiteSpace(normalizedGameDir) && Directory.Exists(normalizedGameDir))
            {
                try
                {
                    var w = new FileSystemWatcher(normalizedGameDir, "Config.ini")
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                        EnableRaisingEvents = !_context.IsGameRunning
                    };
                    w.Changed += OnExternalDisplayGraphicsFileChanged;
                    w.Created += OnExternalDisplayGraphicsFileChanged;
                    w.Renamed += OnExternalDisplayGraphicsFileChanged;
                    _configWatcher = w;
                    _watchedConfigDir = normalizedGameDir;
                }
                catch
                {
                    // Non-fatal
                }
            }
        }

        var plrPath = DisplayGraphicsSettingsService.ResolvePlrPath(normalizedGameDir, profileName);
        var plrDir = string.IsNullOrWhiteSpace(plrPath) ? string.Empty : (Path.GetDirectoryName(plrPath) ?? string.Empty);
        if (!string.Equals(_watchedPlrDir, plrDir, StringComparison.OrdinalIgnoreCase))
        {
            _plrWatcher?.Dispose();
            _plrWatcher = null;
            _watchedPlrDir = null;

            if (!string.IsNullOrWhiteSpace(plrDir) && Directory.Exists(plrDir))
            {
                try
                {
                    var w = new FileSystemWatcher(plrDir, "*.*")
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                        EnableRaisingEvents = !_context.IsGameRunning
                    };
                    w.Changed += OnExternalDisplayGraphicsFileChanged;
                    w.Created += OnExternalDisplayGraphicsFileChanged;
                    w.Renamed += OnExternalDisplayGraphicsFileChanged;
                    _plrWatcher = w;
                    _watchedPlrDir = plrDir;
                }
                catch
                {
                    // Non-fatal
                }
            }
        }
    }

    private void OnExternalDisplayGraphicsFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_context.IsGameRunning || DateTime.UtcNow < _suppressExternalReloadUntilUtc)
        {
            return;
        }

        if (Interlocked.Exchange(ref _externalReloadQueued, 1) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400);
                if (DateTime.UtcNow < _suppressExternalReloadUntilUtc)
                {
                    return;
                }

                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is not null && !dispatcher.HasShutdownStarted)
                {
                    await dispatcher.InvokeAsync(() =>
                    {
                        ReloadDisplayAndGraphics(isExternalTrigger: true);
                        if (ListeningBinding is null)
                        {
                            ReloadControlBindings(isExternalTrigger: true);
                        }
                    });
                }
            }
            catch
            {
                // Ignore transient file lock errors while game/rF Config is writing
            }
            finally
            {
                Interlocked.Exchange(ref _externalReloadQueued, 0);
            }
        });
    }

    [RelayCommand]
    public void ReloadDisplayAndGraphics(bool isExternalTrigger = false)
    {
        if (_isLoadingDisplayGraphics)
        {
            return;
        }

        _isLoadingDisplayGraphics = true;
        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            EnsureDisplayGraphicsWatchers(gameDir, profile);

            var disp = _displayGraphicsService.ReadDisplaySettings(gameDir);
            ConfigIniExists = disp.ConfigExists;
            DisplayWindowedMode = disp.WindowedMode;
            DisplayVSync = disp.VSync;
            DisplayWidescreenUi = disp.WidescreenUI;
            ShowDx7Warning = disp.ConfigExists && disp.ShaderLevel == 1;
            DisplayShaderLevel = disp.ShaderLevel == 1 ? 3 : disp.ShaderLevel;
            DisplayFsaa = FsaaOptions.Any(o => o.Value == disp.Fsaa) ? disp.Fsaa : 0;
            DisplayVideoRefresh = RefreshRateOptions.Any(o => o.Value == disp.VideoRefresh) ? disp.VideoRefresh : 0;
            DisplayVideoModeText = disp.VideoMode.HasValue ? $"VideoMode={disp.VideoMode.Value}" : "-";

            var plr = _displayGraphicsService.ReadPlrGraphicsSettings(gameDir, profile);
            PlrGraphicsExists = plr.PlrExists;
            PlrTrackDetail = plr.TrackDetail;
            PlrPlayerDetail = plr.PlayerDetail;
            PlrOpponentDetail = plr.OpponentDetail;
            PlrTextureDetail = plr.TextureDetail;
            PlrTextureFilter = plr.TextureFilter;
            PlrSpecialFx = plr.SpecialFx;
            PlrShadows = plr.Shadows;
            PlrShadowBlur = plr.ShadowBlur;
            PlrRearview = plr.Rearview;
            PlrMaxVisibleVehiclesText = plr.MaxVisibleVehicles.ToString(CultureInfo.InvariantCulture);
            PlrVerticalFovText = plr.VerticalFovAngle.ToString(CultureInfo.InvariantCulture);
            PlrMaxFramerateText = plr.MaxFramerate.ToString(CultureInfo.InvariantCulture);

            var diff = _displayGraphicsService.ReadDifficultySettings(gameDir, profile);
            DiffTractionControl = diff.TractionControl;
            DiffAntilockBrakes = diff.AntilockBrakes;
            DiffStabilityControl = diff.StabilityControl;
            DiffSteeringHelp = diff.SteeringHelp;
            DiffBrakeHelp = diff.BrakeHelp;
            DiffShiftMode = diff.ShiftMode;
            DiffOppositeLock = diff.OppositeLock;
            DiffSpinRecovery = diff.SpinRecovery;
            DiffAutoClutch = diff.AutoClutch;
            DiffAutoPit = diff.AutoPit;
            DiffInvulnerability = diff.Invulnerability;
            DiffAiStrength = diff.AiDriverStrength;
            DiffDamageMultiplier = diff.DamageMultiplier;

            if (isExternalTrigger)
            {
                DisplayGraphicsSyncStatus = _loc.Format("Set_SyncExternalReload", DateTime.Now);
            }
            else if (!disp.ConfigExists)
            {
                DisplayGraphicsSyncStatus = _loc["Set_SyncMissing"];
            }
            else if (plr.PlrExists)
            {
                DisplayGraphicsSyncStatus = _loc.Format("Set_SyncSynced", plr.ProfileName, DateTime.Now);
            }
            else
            {
                DisplayGraphicsSyncStatus = _loc.Format("Set_SyncConfigOnly", DateTime.Now);
            }
        }
        catch (Exception ex)
        {
            DisplayGraphicsSyncStatus = _loc.Format("Status_RefreshFailed", ex.Message);
        }
        finally
        {
            _isLoadingDisplayGraphics = false;
        }
    }

    [RelayCommand]
    private void ApplyDisplayGraphics()
    {
        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            _suppressExternalReloadUntilUtc = DateTime.UtcNow.AddSeconds(1.5);

            if (ConfigIniExists && Directory.Exists(gameDir))
            {
                var currentDisp = _displayGraphicsService.ReadDisplaySettings(gameDir);
                var updatedDisp = currentDisp with
                {
                    WindowedMode = DisplayWindowedMode,
                    VSync = DisplayVSync,
                    WidescreenUI = DisplayWidescreenUi,
                    ShaderLevel = DisplayShaderLevel,
                    Fsaa = DisplayFsaa,
                    VideoRefresh = DisplayVideoRefresh
                };
                _displayGraphicsService.WriteDisplaySettings(gameDir, updatedDisp);
                ShowDx7Warning = false;
            }

            if (PlrGraphicsExists && Directory.Exists(gameDir) && !string.IsNullOrWhiteSpace(profile))
            {
                var maxVehicles = int.TryParse(PlrMaxVisibleVehiclesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mv) ? mv : 16;
                var fov = int.TryParse(PlrVerticalFovText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fv) ? fv : 34;
                var maxFps = int.TryParse(PlrMaxFramerateText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fps) ? fps : 0;

                var currentPlr = _displayGraphicsService.ReadPlrGraphicsSettings(gameDir, profile);
                var updatedPlr = currentPlr with
                {
                    TrackDetail = PlrTrackDetail,
                    PlayerDetail = PlrPlayerDetail,
                    OpponentDetail = PlrOpponentDetail,
                    TextureDetail = PlrTextureDetail,
                    TextureFilter = PlrTextureFilter,
                    SpecialFx = PlrSpecialFx,
                    Shadows = PlrShadows,
                    ShadowBlur = PlrShadowBlur,
                    Rearview = PlrRearview,
                    MaxVisibleVehicles = maxVehicles,
                    VerticalFovAngle = fov,
                    MaxFramerate = maxFps
                };
                _displayGraphicsService.WritePlrGraphicsSettings(gameDir, profile, updatedPlr);
            }

            DisplayGraphicsSyncStatus = _loc.Format("Set_SyncApplied", DateTime.Now);
            _context.StatusMessage = DisplayGraphicsSyncStatus;
        }
        catch (Exception ex)
        {
            DisplayGraphicsSyncStatus = _loc.Format("Status_RefreshFailed", ex.Message);
            _context.StatusMessage = DisplayGraphicsSyncStatus;
        }
    }

    [RelayCommand]
    private void ApplyDifficultySettings()
    {
        if (!PlrGraphicsExists)
        {
            return;
        }

        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            _suppressExternalReloadUntilUtc = DateTime.UtcNow.AddSeconds(1.5);

            var model = new PlrDifficultySettings(
                PlrExists: true,
                ProfileName: profile,
                TractionControl: DiffTractionControl,
                AntilockBrakes: DiffAntilockBrakes,
                StabilityControl: DiffStabilityControl,
                SteeringHelp: DiffSteeringHelp,
                BrakeHelp: DiffBrakeHelp,
                ShiftMode: DiffShiftMode,
                OppositeLock: DiffOppositeLock,
                SpinRecovery: DiffSpinRecovery,
                AutoClutch: DiffAutoClutch,
                AutoPit: DiffAutoPit,
                Invulnerability: DiffInvulnerability,
                AiDriverStrength: (int)Math.Round(DiffAiStrength),
                DamageMultiplier: (int)Math.Round(DiffDamageMultiplier));

            _displayGraphicsService.WriteDifficultySettings(gameDir, profile, model);
            DisplayGraphicsSyncStatus = _loc.Format("Set_DiffSaved", DateTime.Now);
            _context.StatusMessage = DisplayGraphicsSyncStatus;
        }
        catch (Exception ex)
        {
            DisplayGraphicsSyncStatus = _loc.Format("Status_RefreshFailed", ex.Message);
            _context.StatusMessage = DisplayGraphicsSyncStatus;
        }
    }

    [RelayCommand]
    private void ApplyGraphicsPreset(string? presetName)
    {
        if (!Enum.TryParse<GraphicsQualityPreset>(presetName, ignoreCase: true, out var preset))
        {
            return;
        }

        try
        {
            var gameDir = (GameDir ?? string.Empty).Trim();
            var profile = (SelectedProfile ?? string.Empty).Trim();
            if (!Directory.Exists(gameDir) || string.IsNullOrWhiteSpace(profile))
            {
                DisplayGraphicsSyncStatus = _loc["Set_NoPlrWarning"];
                return;
            }

            _suppressExternalReloadUntilUtc = DateTime.UtcNow.AddSeconds(1.5);
            _inPlacePresetService.ApplyPreset(gameDir, profile, preset);
            ReloadDisplayAndGraphics(isExternalTrigger: false);

            var def = InPlaceGraphicsPresetService.GetDefinition(preset);
            var label = _loc.IsEnglish ? def.DisplayNameEn : def.DisplayNameTr;
            DisplayGraphicsSyncStatus = _loc.Format("Set_PresetApplied", label, DateTime.Now);
            _context.StatusMessage = DisplayGraphicsSyncStatus;
        }
        catch (Exception ex)
        {
            DisplayGraphicsSyncStatus = _loc.Format("Status_RefreshFailed", ex.Message);
            _context.StatusMessage = DisplayGraphicsSyncStatus;
        }
    }

    public void Dispose()
    {
        _controllerPollTimer.Stop();
        _configWatcher?.Dispose();
        _plrWatcher?.Dispose();
        _configWatcher = null;
        _plrWatcher = null;
    }

    [RelayCommand]
    public void RefreshProfiles()
    {
        var previous = SelectedProfile ?? string.Empty;
        var prevSync = _isSyncingFromContext;
        _isSyncingFromContext = true;
        try
        {
            AvailableProfiles.Clear();
            if (string.IsNullOrWhiteSpace(GameDir) || !Directory.Exists(GameDir))
            {
                DetectedProfilesInfoText = _loc["Prof_GameDirRequired"];
                return;
            }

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
        finally
        {
            _isSyncingFromContext = prevSync;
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

            if (ConfigIniExists || PlrGraphicsExists)
            {
                ApplyDisplayGraphics();
            }

            if (PlrGraphicsExists)
            {
                ApplyDifficultySettings();
            }

            if (ControllerIniExists)
            {
                ApplyControllerSensitivity();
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
