using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class DedicatedServerViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Maximum join password length allowed for rFactor 1 compatibility (overly long passwords
    /// cause rFactor 1 clients to stop responding during server join). Auto-generated passwords
    /// use 10 lowercase hex characters (5 random bytes), verified safe in v4.0.2.
    /// </summary>
    public const int MaxRfactorJoinPasswordLength = 15;

    private static string GenerateSafeJoinPassword() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();

    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private readonly DispatcherTimer _statusTimer;
    private readonly BuiltInCompanionService _builtInCompanion = new();
    private bool _isPollingStatus;
    private int? _runningGamePort;

    public ObservableCollection<string> AvailableMods { get; } = new();
    public ObservableCollection<string> AvailableTracks { get; } = new();
    public ObservableCollection<string> FilteredAvailableTracks { get; } = new();
    public ObservableCollection<string> TrackRotation { get; } = new();
    public ObservableCollection<string> MechanicalFailureOptions { get; } = new();
    public ObservableCollection<string> MultiplierOptions { get; } = new();
    public ObservableCollection<string> FlagRulesOptions { get; } = new(["None", "Black Only", "Full"]);
    public ObservableCollection<string> FormationLapOptions { get; } = new(["Standing", "Rolling"]);
    public ObservableCollection<string> WeatherModeOptions { get; } = new(["0 - Sunny", "1 - Overcast", "2 - Rainy", "3 - Monsoon", "4 - Random", "5 - Season", "6 - Scripted"]);
    public ObservableCollection<string> PresetNames { get; } = new();

    [ObservableProperty]
    private string _selectedMod = "F1_Challenge";

    [ObservableProperty]
    private string? _selectedAvailableTrack;

    [ObservableProperty]
    private string? _selectedRotationTrack;

    [ObservableProperty]
    private int _selectedRotationIndex = -1;

    [ObservableProperty]
    private int _maxPlayers = 30;

    [ObservableProperty]
    private int _gamePort = 34397;

    [ObservableProperty]
    private int _queryPort = 34297;

    [ObservableProperty]
    private int _practiceMinutes = 30;

    [ObservableProperty]
    private int _qualifyingMinutes = 15;

    [ObservableProperty]
    private int _raceLaps = 20;

    [ObservableProperty]
    private string _gamePortText = "34397";

    [ObservableProperty]
    private string _queryPortText = "34297";

    [ObservableProperty]
    private string _maxPlayersText = "30";

    [ObservableProperty]
    private string _practiceMinutesText = "30";

    [ObservableProperty]
    private string _qualifyingMinutesText = "15";

    [ObservableProperty]
    private string _raceLapsText = "20";

    [ObservableProperty]
    private bool _isGamePortInvalid;

    [ObservableProperty]
    private bool _isQueryPortInvalid;

    [ObservableProperty]
    private bool _isMaxPlayersInvalid;

    [ObservableProperty]
    private bool _isPracticeMinutesInvalid;

    [ObservableProperty]
    private bool _isQualifyingMinutesInvalid;

    [ObservableProperty]
    private bool _isRaceLapsInvalid;

    [ObservableProperty]
    private bool _hasValidationError;

    [ObservableProperty]
    private string _validationErrorText = string.Empty;

    [ObservableProperty]
    private int _selectedMechanicalFailureIndex = 1;

    [ObservableProperty]
    private int _selectedTireWearIndex = 1;

    [ObservableProperty]
    private int _selectedFuelUsageIndex = 1;

    [ObservableProperty]
    private bool _useRotatingPassword;

    [ObservableProperty]
    private bool _allowF11999 = true;

    [ObservableProperty]
    private bool _allowF12000 = true;

    [ObservableProperty]
    private bool _allowF12001 = true;

    [ObservableProperty]
    private bool _allowF12002 = true;

    [ObservableProperty]
    private string _serverName = "rFChallenge 99-02 Server";

    [ObservableProperty]
    private string _adminPassword = string.Empty;

    [ObservableProperty]
    private int _damageMultiplier = 50;

    [ObservableProperty]
    private int _selectedFlagRulesIndex = 2;

    [ObservableProperty]
    private int _selectedFormationLapIndex;

    [ObservableProperty]
    private bool _allowTractionControl = true;

    [ObservableProperty]
    private bool _allowAbs = true;

    [ObservableProperty]
    private bool _allowAutoClutch = true;

    [ObservableProperty]
    private bool _recordServerReplays;

    [ObservableProperty]
    private int _aiOpponents;

    [ObservableProperty]
    private int _aiStrength = 95;

    [ObservableProperty]
    private int _aiAggression = 50;

    [ObservableProperty]
    private int _selectedWeatherModeIndex = 6;

    [ObservableProperty]
    private string _trackSearchQuery = string.Empty;

    [ObservableProperty]
    private string _presetNameInput = string.Empty;

    [ObservableProperty]
    private string? _selectedPresetName;

    [ObservableProperty]
    private string _activeDriversText = "-";

    [ObservableProperty]
    private string _manualJoinPassword = string.Empty;

    [ObservableProperty]
    private string _activeJoinPassword = string.Empty;

    [ObservableProperty]
    private bool _hasActiveJoinPassword;

    [ObservableProperty]
    private bool _isServerRunning;

    [ObservableProperty]
    private string _pidText = "-";

    [ObservableProperty]
    private string _uptimeText = "-";

    [ObservableProperty]
    private bool _portReachable;

    [ObservableProperty]
    private string _portStatusText = string.Empty;

    [ObservableProperty]
    private string _manifestSignStatus = string.Empty;

    public bool IsAdminMode => _context.Settings.IsAdminMode;
    public bool IsOnlineGateBlocked => !_context.CanUseOnlineFeatures;
    public string OnlineGateBlockReason => _context.OnlineGateBlockReason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedActivePassword))]
    [NotifyPropertyChangedFor(nameof(TogglePasswordButtonText))]
    private bool _isActivePasswordVisible;

    public string DisplayedActivePassword =>
        string.IsNullOrEmpty(ActiveJoinPassword)
            ? "-"
            : (IsActivePasswordVisible ? ActiveJoinPassword : new string('•', ActiveJoinPassword.Length));

    public string TogglePasswordButtonText =>
        IsActivePasswordVisible ? _loc["Ded_HidePassword"] : _loc["Ded_ShowPassword"];

    [RelayCommand]
    private void ToggleActivePasswordVisibility()
    {
        IsActivePasswordVisible = !IsActivePasswordVisible;
    }

    public DedicatedServerViewModel(LauncherContext context)
    {
        _context = context;
        _portStatusText = _loc["Common_Offline"];
        _manifestSignStatus = _loc["Common_Ready"];

        PopulateLocalizedOptions();

        _context.SettingsChanged += (_, _) => RefreshDiscovery();
        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LauncherContext.IsBusy)
                or nameof(LauncherContext.CanUseOnlineFeatures)
                or nameof(LauncherContext.OnlineGateBlockReason))
            {
                OnPropertyChanged(nameof(IsOnlineGateBlocked));
                OnPropertyChanged(nameof(OnlineGateBlockReason));
                NotifyServerCommandsChanged();
            }
            else if (e.PropertyName == nameof(LauncherContext.IsGameRunning))
            {
                UpdateStatusTimerInterval();
            }
        };

        _loc.LanguageChanged += (_, _) =>
        {
            PopulateLocalizedOptions();
            ValidateNumericInputs();
            if (!IsServerRunning)
            {
                PortStatusText = _loc["Common_Offline"];
            }
            if (string.Equals(ManifestSignStatus, "Ready", StringComparison.Ordinal) ||
                string.Equals(ManifestSignStatus, "Hazır", StringComparison.Ordinal))
            {
                ManifestSignStatus = _loc["Common_Ready"];
            }
        };

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += async (_, _) =>
        {
            try
            {
                await PollServerStatusAsync();
            }
            catch (Exception ex)
            {
                _context.StatusMessage = _loc.Format("Ded_PollError", ex.Message);
            }
        };
    }

    private void UpdateStatusTimerInterval()
    {
        var desired = _context.IsGameRunning
            ? TimeSpan.FromSeconds(61)
            : TimeSpan.FromSeconds(2);
        if (_statusTimer.Interval != desired)
        {
            _statusTimer.Interval = desired;
        }

        if (!_context.IsGameRunning && IsServerRunning)
        {
            _ = PollServerStatusAsync();
        }
    }

    partial void OnIsServerRunningChanged(bool value)
    {
        NotifyServerCommandsChanged();
    }

    partial void OnHasActiveJoinPasswordChanged(bool value)
    {
        CopyActivePasswordCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(DisplayedActivePassword));
    }

    partial void OnActiveJoinPasswordChanged(string value)
    {
        OnPropertyChanged(nameof(DisplayedActivePassword));
    }

    partial void OnGamePortTextChanged(string value) => ValidateNumericInputs();
    partial void OnQueryPortTextChanged(string value) => ValidateNumericInputs();
    partial void OnMaxPlayersTextChanged(string value) => ValidateNumericInputs();
    partial void OnPracticeMinutesTextChanged(string value) => ValidateNumericInputs();
    partial void OnQualifyingMinutesTextChanged(string value) => ValidateNumericInputs();
    partial void OnRaceLapsTextChanged(string value) => ValidateNumericInputs();

    private void NotifyServerCommandsChanged()
    {
        StartServerCommand.NotifyCanExecuteChanged();
        StopServerCommand.NotifyCanExecuteChanged();
        RotatePasswordNowCommand.NotifyCanExecuteChanged();
        JoinMyServerCommand.NotifyCanExecuteChanged();
        OneClickSignManifestCommand.NotifyCanExecuteChanged();
        CopyActivePasswordCommand.NotifyCanExecuteChanged();
    }

    private bool ValidateNumericInputs()
    {
        var portOk = int.TryParse(GamePortText?.Trim(), out var parsedPort) && parsedPort is >= 1 and <= 65535;
        var queryPortOk = int.TryParse(QueryPortText?.Trim(), out var parsedQueryPort) && parsedQueryPort is >= 1 and <= 65535;
        var samePorts = portOk && queryPortOk && parsedPort == parsedQueryPort;
        var maxOk = int.TryParse(MaxPlayersText?.Trim(), out var parsedMax) && parsedMax is >= 1 and <= 104;
        var pracOk = int.TryParse(PracticeMinutesText?.Trim(), out var parsedPrac) && parsedPrac >= 0;
        var qualOk = int.TryParse(QualifyingMinutesText?.Trim(), out var parsedQual) && parsedQual >= 0;
        var lapsOk = int.TryParse(RaceLapsText?.Trim(), out var parsedLaps) && parsedLaps >= 0;

        IsGamePortInvalid = !portOk || samePorts;
        IsQueryPortInvalid = !queryPortOk || samePorts;
        IsMaxPlayersInvalid = !maxOk;
        IsPracticeMinutesInvalid = !pracOk;
        IsQualifyingMinutesInvalid = !qualOk;
        IsRaceLapsInvalid = !lapsOk;

        if (portOk) GamePort = parsedPort;
        if (queryPortOk) QueryPort = parsedQueryPort;
        if (maxOk) MaxPlayers = parsedMax;
        if (pracOk) PracticeMinutes = parsedPrac;
        if (qualOk) QualifyingMinutes = parsedQual;
        if (lapsOk) RaceLaps = parsedLaps;

        var errors = new List<string>();
        if (!portOk) errors.Add(_loc["Ded_ErrInvalidPort"]);
        if (!queryPortOk) errors.Add(_loc["Ded_ErrInvalidQueryPort"]);
        if (samePorts) errors.Add(_loc["Ded_ErrSamePorts"]);
        if (!maxOk) errors.Add(_loc["Ded_ErrInvalidMaxPlayers"]);
        if (!pracOk) errors.Add(_loc["Ded_ErrInvalidPractice"]);
        if (!qualOk) errors.Add(_loc["Ded_ErrInvalidQualifying"]);
        if (!lapsOk) errors.Add(_loc["Ded_ErrInvalidRaceLaps"]);

        HasValidationError = errors.Count > 0;
        ValidationErrorText = string.Join(" ", errors);
        StartServerCommand.NotifyCanExecuteChanged();
        return !HasValidationError;
    }

    private void PopulateLocalizedOptions()
    {
        var savedFail = SelectedMechanicalFailureIndex;
        var savedTire = SelectedTireWearIndex;
        var savedFuel = SelectedFuelUsageIndex;

        MechanicalFailureOptions.Clear();
        MechanicalFailureOptions.Add(_loc["Ded_FailOff"]);
        MechanicalFailureOptions.Add(_loc["Ded_FailNormal"]);
        MechanicalFailureOptions.Add(_loc["Ded_FailTimeScaled"]);

        MultiplierOptions.Clear();
        MultiplierOptions.Add(_loc["Ded_MultOff"]);
        for (var i = 1; i <= 7; i++)
        {
            MultiplierOptions.Add($"{i}x");
        }

        SelectedMechanicalFailureIndex = Math.Clamp(savedFail, 0, MechanicalFailureOptions.Count - 1);
        SelectedTireWearIndex = Math.Clamp(savedTire, 0, MultiplierOptions.Count - 1);
        SelectedFuelUsageIndex = Math.Clamp(savedFuel, 0, MultiplierOptions.Count - 1);
    }

    [RelayCommand]
    public void RefreshDiscovery()
    {
        var previousMod = SelectedMod;
        AvailableMods.Clear();
        AvailableTracks.Clear();

        var gameDir = _context.Settings.GameDir;
        if (!Directory.Exists(gameDir))
        {
            return;
        }

        try
        {
            foreach (var mod in _context.ConfigManager.DiscoverMods(gameDir))
            {
                AvailableMods.Add(mod);
            }

            if (AvailableMods.Count > 0)
            {
                SelectedMod = !string.IsNullOrWhiteSpace(previousMod) &&
                              AvailableMods.Contains(previousMod, StringComparer.OrdinalIgnoreCase)
                    ? previousMod
                    : AvailableMods[0];
            }
            else
            {
                SelectedMod = string.Empty;
            }

            foreach (var track in _context.ConfigManager.DiscoverTracks(gameDir))
            {
                AvailableTracks.Add(track);
            }

            ApplyTrackFilter();
            LoadPresetNames();
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Status_RefreshFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void AddTrackToRotation()
    {
        if (!string.IsNullOrWhiteSpace(SelectedAvailableTrack))
        {
            TrackRotation.Add(SelectedAvailableTrack);
        }
    }

    [RelayCommand]
    private void RemoveTrackFromRotation()
    {
        if (SelectedRotationIndex >= 0 && SelectedRotationIndex < TrackRotation.Count)
        {
            TrackRotation.RemoveAt(SelectedRotationIndex);
        }
        else if (SelectedRotationTrack is not null)
        {
            TrackRotation.Remove(SelectedRotationTrack);
        }
    }

    [RelayCommand]
    private void MoveTrackUp()
    {
        var idx = SelectedRotationIndex >= 0 && SelectedRotationIndex < TrackRotation.Count
            ? SelectedRotationIndex
            : (SelectedRotationTrack is null ? -1 : TrackRotation.IndexOf(SelectedRotationTrack));
        if (idx > 0)
        {
            TrackRotation.Move(idx, idx - 1);
            SelectedRotationIndex = idx - 1;
        }
    }

    [RelayCommand]
    private void MoveTrackDown()
    {
        var idx = SelectedRotationIndex >= 0 && SelectedRotationIndex < TrackRotation.Count
            ? SelectedRotationIndex
            : (SelectedRotationTrack is null ? -1 : TrackRotation.IndexOf(SelectedRotationTrack));
        if (idx >= 0 && idx < TrackRotation.Count - 1)
        {
            TrackRotation.Move(idx, idx + 1);
            SelectedRotationIndex = idx + 1;
        }
    }

    private void ValidateStartSettings()
    {
        if (!ValidateNumericInputs())
        {
            throw new InvalidOperationException(ValidationErrorText);
        }

        if (string.IsNullOrWhiteSpace(SelectedMod))
        {
            throw new InvalidOperationException(_loc["Ded_ErrNoMod"]);
        }
    }

    private void ApplyConfigFiles(string targetDir)
    {
        var profile = _context.Settings.DriverProfile;
        if (!Directory.Exists(targetDir))
        {
            return;
        }

        ValidateStartSettings();

        var failRate = Math.Clamp(SelectedMechanicalFailureIndex, 0, 2);
        var tireMult = Math.Clamp(SelectedTireWearIndex, 0, 7);
        var fuelMult = Math.Clamp(SelectedFuelUsageIndex, 0, 7);

        var modRfm = SelectedMod.EndsWith(".rfm", StringComparison.OrdinalIgnoreCase)
            ? SelectedMod
            : $"{SelectedMod}.rfm";

        _context.ConfigManager.UpdatePlayerPlr(
            targetDir,
            profile,
            recordReplays: RecordServerReplays,
            multiFailureRate: failRate,
            multiTireWearMultiplier: tireMult,
            multiFuelUsageMultiplier: fuelMult,
            gameDescription: modRfm,
            multiRaceLaps: RaceLaps,
            multiAllowedVehicles: BuildMultiAllowedVehicles(),
            multiDamageMultiplier: Math.Clamp(DamageMultiplier, 0, 100),
            multiFlagRules: Math.Clamp(SelectedFlagRulesIndex, 0, 2),
            multiFormationLap: Math.Clamp(SelectedFormationLapIndex, 0, 1),
            multiOpponents: Math.Clamp(AiOpponents, 0, 21),
            aiStrength: Math.Clamp(AiStrength, 70, 120),
            aiAggression: Math.Clamp(AiAggression, 0, 100),
            allowTractionControl: AllowTractionControl,
            allowAbs: AllowAbs,
            allowAutoClutch: AllowAutoClutch);

        _context.ConfigManager.UpdateMultiplayerIni(
            targetDir,
            profile,
            maxMpPlayers: MaxPlayers,
            portStart: GamePort,
            queryPortStart: QueryPort,
            practice1Time: PracticeMinutes,
            qualifyingTime: QualifyingMinutes,
            serverName: ServerName,
            adminPassword: string.IsNullOrWhiteSpace(AdminPassword) ? null : AdminPassword,
            netConnectionType: 6,
            upstreamRatedKbps: 8000,
            downstreamRatedKbps: 16000,
            maxDataPerClient: 256,
            lessenRestrictions: 0,
            disableLegacyMatchmakerPolling: true);

        _context.ConfigManager.UpdateRfeWeatherIni(targetDir, SelectedWeatherModeIndex);

        _context.ConfigManager.UpdateDedicatedIni(
            targetDir,
            profile,
            SelectedMod,
            maxClients: MaxPlayers,
            tracks: TrackRotation.Count > 0 ? TrackRotation : null);
    }

    private string BuildMultiAllowedVehicles()
    {
        var seasons = new List<string>(4);
        if (AllowF11999) seasons.Add("F1_1999");
        if (AllowF12000) seasons.Add("F1_2000");
        if (AllowF12001) seasons.Add("F1_2001");
        if (AllowF12002) seasons.Add("F1_2002");
        if (seasons.Count == 0)
        {
            throw new InvalidOperationException("Select at least one F1 season (1999, 2000, 2001, or 2002).");
        }

        return "|" + string.Join("|", seasons);
    }

    private bool CanStartServer() => !IsServerRunning && !_context.IsBusy && _context.CanUseOnlineFeatures;
    private bool CanStopOrRotateServer() => IsServerRunning && !_context.IsBusy;
    private bool CanSignManifest() => !_context.IsBusy;
    private bool CanCopyActivePassword() => HasActiveJoinPassword && !string.IsNullOrEmpty(ActiveJoinPassword);

    [RelayCommand(CanExecute = nameof(CanStopOrRotateServer))]
    private async Task JoinMyServerAsync()
    {
        if (!IsServerRunning)
        {
            return;
        }

        var hostIp = ResolvePreferredLocalHostIp();
        var endpoint = $"{hostIp}:{QueryPort}";
        var companionUrl = _builtInCompanion.IsRunning ? "http://127.0.0.1:5099" : null;
        var pwd = string.IsNullOrWhiteSpace(ActiveJoinPassword) ? null : ActiveJoinPassword;

        await _context.LaunchGameAsync(
            connectEndpoint: endpoint,
            companionUrl: companionUrl,
            directPassword: pwd);
    }

    private static string ResolvePreferredLocalHostIp()
    {
        try
        {
            var ips = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(u => u.Address.ToString())
                .ToList();

            var radmin = ips.FirstOrDefault(ip => ip.StartsWith("26.", StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(radmin)) return radmin;

            var lan = ips.FirstOrDefault(ip => ip.StartsWith("192.168.", StringComparison.Ordinal) || ip.StartsWith("10.", StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(lan)) return lan;
        }
        catch
        {
            // Fallback to loopback
        }

        return "127.0.0.1";
    }

    [RelayCommand(CanExecute = nameof(CanCopyActivePassword))]
    private void CopyActivePassword()
    {
        if (string.IsNullOrEmpty(ActiveJoinPassword))
        {
            return;
        }

        try
        {
            Clipboard.SetText(ActiveJoinPassword);
            _context.StatusMessage = _loc["Ded_PasswordCopied"];
        }
        catch (Exception ex)
        {
            _context.StatusMessage = ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartServer))]
    private async Task StartServerAsync()
    {
        try
        {
            // Always validate numeric inputs & mod selection unconditionally before starting.
            ValidateStartSettings();

            var gameDir = _context.Settings.GameDir;
            var profile = _context.Settings.DriverProfile;

            // Require an existing valid profile instead of letting DedicatedServerSupervisor write a corrupt 2-line stub.
            if (!_context.ConfigManager.HasValidProfile(gameDir, profile))
            {
                _context.StatusMessage = _loc.Format("Ded_ProfileRequired", profile);
                return;
            }

            // Prepare isolated server runtime outside rFactor\ and write all dedicated configs ONLY there.
            var runtimeDir = _context.DedicatedSupervisor.PrepareIsolatedRuntime(gameDir, profile);
            ApplyConfigFiles(runtimeDir);

            // Generate a rFactor-safe (10-char) secret Join Password for built-in Companion Anti-Bypass
            // when rotating password mode is active or no manual password is entered.
            // (rFactor 1 hangs / stops responding with overly long join passwords; 10 chars is verified safe.)
            var trimmedManual = ManualJoinPassword?.Trim() ?? string.Empty;
            if (trimmedManual.Length > MaxRfactorJoinPasswordLength)
            {
                trimmedManual = trimmedManual[..MaxRfactorJoinPasswordLength];
            }

            var initialPassword = (!UseRotatingPassword && !string.IsNullOrEmpty(trimmedManual))
                ? trimmedManual
                : GenerateSafeJoinPassword();

            var startPort = GamePort;
            var startQueryPort = QueryPort;

            await _builtInCompanion.StartAsync(gameDir, SelectedMod, startPort, initialPassword, queryPort: startQueryPort);

            var started = await _context.DedicatedSupervisor.StartAsync(
                new DedicatedServerOptions(
                    gameDir,
                    profile,
                    SelectedMod,
                    MaxPlayers,
                    startPort,
                    startQueryPort),
                initialPassword);

            IsServerRunning = started;
            if (started)
            {
                _runningGamePort = startPort;
                var effectivePwd = _context.DedicatedSupervisor.ActiveJoinPassword ?? initialPassword;
                _builtInCompanion.UpdateJoinPassword(effectivePwd);
                ActiveJoinPassword = effectivePwd;
                HasActiveJoinPassword = !string.IsNullOrEmpty(effectivePwd);
                _statusTimer.Start();
                await PollServerStatusAsync();
                _context.StatusMessage = _loc.Format("Ded_StartedOnPort", startPort);
            }
            else
            {
                await _builtInCompanion.StopAsync();
            }
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Ded_StartFailed", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStopOrRotateServer))]
    private async Task RotatePasswordNowAsync()
    {
        try
        {
            if (!IsServerRunning)
            {
                _context.StatusMessage = _loc["Ded_StartBeforeRotate"];
                return;
            }

            var newPwd = GenerateSafeJoinPassword();
            var restarted = await _context.DedicatedSupervisor.RestartWithNewPasswordAsync(newPwd);
            IsServerRunning = restarted;
            if (restarted)
            {
                _builtInCompanion.UpdateJoinPassword(newPwd);
                ActiveJoinPassword = newPwd;
                HasActiveJoinPassword = true;
                _statusTimer.Start();
                await PollServerStatusAsync();
                _context.StatusMessage = _loc["Ded_PasswordRotatedRestarted"];
            }
            else
            {
                _runningGamePort = null;
                ActiveJoinPassword = string.Empty;
                HasActiveJoinPassword = false;
            }
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Ded_RotateFailed", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStopOrRotateServer))]
    private async Task StopServerAsync()
    {
        try
        {
            _statusTimer.Stop();
            await _context.DedicatedSupervisor.StopAsync();
            await _builtInCompanion.StopAsync();
            IsServerRunning = false;
            _runningGamePort = null;
            ActiveJoinPassword = string.Empty;
            HasActiveJoinPassword = false;
            PidText = "-";
            UptimeText = "-";
            PortReachable = false;
            PortStatusText = _loc["Common_Offline"];
            _context.StatusMessage = _loc["Ded_Stopped"];
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Ded_StopFailed", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignManifest))]
    private async Task OneClickSignManifestAsync()
    {
        if (_context.IsBusy)
        {
            return;
        }

        var keyPath = _context.Settings.LastAdminKeyPath;
        if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
        {
            var dlg = new OpenFileDialog
            {
                Title = _loc["Ded_SelectKeyTitle"],
                Filter = _loc["Ded_KeyFilter"]
            };
            if (dlg.ShowDialog() != true)
            {
                return;
            }
            keyPath = dlg.FileName;
            _context.Settings.LastAdminKeyPath = keyPath;
            await _context.SaveSettingsAsync();
        }

        var signed = false;
        _context.IsBusy = true;
        try
        {
            // Only write dedicated config files into the isolated runtime if a valid profile exists and inputs are valid.
            if (_context.ConfigManager.HasValidProfile(_context.Settings.GameDir, _context.Settings.DriverProfile)
                && File.Exists(Path.Combine(_context.Settings.GameDir, "rFactor Dedicated.exe"))
                && ValidateNumericInputs()
                && !string.IsNullOrWhiteSpace(SelectedMod))
            {
                var runtimeDir = _context.DedicatedSupervisor.PrepareIsolatedRuntime(
                    _context.Settings.GameDir,
                    _context.Settings.DriverProfile);
                ApplyConfigFiles(runtimeDir);
            }

            var keyFile = await AdminKeyFile.LoadAsync(keyPath);
            if (string.IsNullOrWhiteSpace(keyFile.PrivateKeyBase64) || string.IsNullOrWhiteSpace(keyFile.PublicKeyBase64))
            {
                ManifestSignStatus = _loc["Adm_KeyInvalidFormat"];
                _context.StatusMessage = ManifestSignStatus;
                return;
            }

            var privateSeed = Convert.FromBase64String(keyFile.PrivateKeyBase64);
            var publicKey = Convert.FromBase64String(keyFile.PublicKeyBase64);
            var derivedPublicKey = Ed25519CryptoService.DerivePublicKey(privateSeed);
            if (!derivedPublicKey.AsSpan().SequenceEqual(publicKey))
            {
                ManifestSignStatus = _loc["Adm_KeyMismatchError"];
                _context.StatusMessage = ManifestSignStatus;
                return;
            }

            var gameDir = _context.Settings.GameDir;
            var modId = string.IsNullOrWhiteSpace(SelectedMod) ? "F1_Challenge" : SelectedMod;
            var allowLaa = false;
            var exePath = Path.Combine(gameDir, "rFactor.exe");
            if (File.Exists(exePath))
            {
                try
                {
                    var pe = await Task.Run(() => Rf1Launcher.Core.Pe.PeHeaderInspector.InspectFileAsync(exePath));
                    allowLaa = pe.IsLargeAddressAware;
                }
                catch
                {
                    allowLaa = false;
                }
            }

            var builder = new ManifestBuilder();
            var result = await Task.Run(() => builder.BuildAndSignAsync(
                new ManifestBuildOptions(gameDir, ModId: modId, AllowLargeAddressAware: allowLaa),
                privateSeed,
                publicKey));

            ManifestSignStatus = _loc.Format(
                "Ded_SignedStatus",
                result.Manifest.Entries.Count,
                result.Manifest.SignerKeyId,
                result.ManifestSha256[..Math.Min(12, result.ManifestSha256.Length)]);
            _context.StatusMessage = _loc["Ded_ManifestUpdated"];
            _context.InvalidateVerificationCache();
            signed = true;
        }
        catch (Exception ex)
        {
            ManifestSignStatus = _loc.Format("Ded_SignFailed", ex.Message);
            _context.StatusMessage = ManifestSignStatus;
        }
        finally
        {
            _context.IsBusy = false;
        }

        if (signed)
        {
            await _context.RunVerificationAsync(acquireLocks: false);
        }
    }

    private async Task PollServerStatusAsync()
    {
        if (_isPollingStatus)
        {
            return;
        }

        _isPollingStatus = true;
        try
        {
            var status = await _context.DedicatedSupervisor.GetStatusAsync();
            IsServerRunning = status.IsRunning;
            PidText = status.ProcessId?.ToString() ?? "-";
            if (status.Uptime.HasValue)
            {
                var u = status.Uptime.Value;
                UptimeText = $"{(int)u.TotalHours:D2}:{u.Minutes:D2}:{u.Seconds:D2}";
            }
            else
            {
                UptimeText = "-";
            }

            var activePort = _context.DedicatedSupervisor.RunningGamePort ?? _runningGamePort ?? GamePort;
            PortReachable = status.PortReachable;
            PortStatusText = status.IsRunning
                ? (status.PortReachable ? _loc.Format("Ded_Listening", activePort) : _loc.Format("Ded_Starting", activePort))
                : _loc["Common_Offline"];

            var drivers = _builtInCompanion.IsRunning ? _builtInCompanion.GetActiveDrivers() : Array.Empty<string>();
            ActiveDriversText = drivers.Count > 0 ? $"{drivers.Count}: {string.Join(", ", drivers)}" : "-";

            if (!status.IsRunning)
            {
                _statusTimer.Stop();
                _runningGamePort = null;
                ActiveJoinPassword = string.Empty;
                HasActiveJoinPassword = false;
                ActiveDriversText = "-";
            }
        }
        finally
        {
            _isPollingStatus = false;
        }
    }

    partial void OnTrackSearchQueryChanged(string value) => ApplyTrackFilter();

    private void ApplyTrackFilter()
    {
        var query = (TrackSearchQuery ?? string.Empty).Trim();
        FilteredAvailableTracks.Clear();
        foreach (var track in AvailableTracks)
        {
            if (string.IsNullOrEmpty(query) || track.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredAvailableTracks.Add(track);
            }
        }
    }

    private sealed record DedicatedServerPreset(
        string Name,
        string ServerName,
        string Mod,
        int MaxPlayers,
        int PracticeMinutes,
        int QualifyingMinutes,
        int RaceLaps,
        bool Allow1999,
        bool Allow2000,
        bool Allow2001,
        bool Allow2002,
        int DamageMultiplier,
        int FlagRulesIndex,
        int FormationLapIndex,
        bool AllowTc,
        bool AllowAbs,
        bool AllowAutoClutch,
        int AiOpponents,
        int AiStrength,
        int AiAggression,
        int WeatherModeIndex,
        int MechFailIndex,
        int TireWearIndex,
        int FuelUsageIndex,
        List<string> Tracks,
        bool RecordServerReplays = false);

    private static string PresetsFilePath => Path.Combine(LauncherSettingsStore.AppDataDirectory, "server-presets.json");

    private Dictionary<string, DedicatedServerPreset> ReadPresets()
    {
        try
        {
            if (File.Exists(PresetsFilePath))
            {
                var json = File.ReadAllText(PresetsFilePath);
                var list = JsonSerializer.Deserialize<List<DedicatedServerPreset>>(json);
                if (list is not null)
                {
                    return list.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
            // Ignore malformed preset file.
        }
        return new Dictionary<string, DedicatedServerPreset>(StringComparer.OrdinalIgnoreCase);
    }

    private void LoadPresetNames()
    {
        var prev = SelectedPresetName;
        PresetNames.Clear();
        foreach (var name in ReadPresets().Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            PresetNames.Add(name);
        }
        if (!string.IsNullOrWhiteSpace(prev) && PresetNames.Contains(prev, StringComparer.OrdinalIgnoreCase))
        {
            SelectedPresetName = prev;
        }
    }

    [RelayCommand]
    private void SavePreset()
    {
        var name = string.IsNullOrWhiteSpace(PresetNameInput) ? SelectedPresetName : PresetNameInput.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            _context.StatusMessage = "Enter a preset name first.";
            return;
        }

        var map = ReadPresets();
        map[name] = new DedicatedServerPreset(
            name, ServerName, SelectedMod, MaxPlayers, PracticeMinutes, QualifyingMinutes, RaceLaps,
            AllowF11999, AllowF12000, AllowF12001, AllowF12002,
            DamageMultiplier, SelectedFlagRulesIndex, SelectedFormationLapIndex,
            AllowTractionControl, AllowAbs, AllowAutoClutch,
            AiOpponents, AiStrength, AiAggression, SelectedWeatherModeIndex,
            SelectedMechanicalFailureIndex, SelectedTireWearIndex, SelectedFuelUsageIndex,
            TrackRotation.ToList(), RecordServerReplays);

        Directory.CreateDirectory(LauncherSettingsStore.AppDataDirectory);
        File.WriteAllText(PresetsFilePath, JsonSerializer.Serialize(map.Values.ToList(), new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        LoadPresetNames();
        SelectedPresetName = name;
        _context.StatusMessage = $"Preset saved: {name}";
    }

    [RelayCommand]
    private void LoadPreset()
    {
        if (string.IsNullOrWhiteSpace(SelectedPresetName))
        {
            return;
        }

        if (!ReadPresets().TryGetValue(SelectedPresetName, out var p))
        {
            return;
        }

        ServerName = p.ServerName;
        if (AvailableMods.Contains(p.Mod, StringComparer.OrdinalIgnoreCase)) SelectedMod = p.Mod;
        MaxPlayers = p.MaxPlayers;
        PracticeMinutes = p.PracticeMinutes;
        QualifyingMinutes = p.QualifyingMinutes;
        RaceLaps = p.RaceLaps;
        AllowF11999 = p.Allow1999;
        AllowF12000 = p.Allow2000;
        AllowF12001 = p.Allow2001;
        AllowF12002 = p.Allow2002;
        DamageMultiplier = p.DamageMultiplier;
        SelectedFlagRulesIndex = Math.Clamp(p.FlagRulesIndex, 0, FlagRulesOptions.Count - 1);
        SelectedFormationLapIndex = Math.Clamp(p.FormationLapIndex, 0, FormationLapOptions.Count - 1);
        AllowTractionControl = p.AllowTc;
        AllowAbs = p.AllowAbs;
        AllowAutoClutch = p.AllowAutoClutch;
        AiOpponents = p.AiOpponents;
        AiStrength = p.AiStrength;
        AiAggression = p.AiAggression;
        SelectedWeatherModeIndex = Math.Clamp(p.WeatherModeIndex, 0, WeatherModeOptions.Count - 1);
        SelectedMechanicalFailureIndex = Math.Clamp(p.MechFailIndex, 0, MechanicalFailureOptions.Count - 1);
        SelectedTireWearIndex = Math.Clamp(p.TireWearIndex, 0, MultiplierOptions.Count - 1);
        SelectedFuelUsageIndex = Math.Clamp(p.FuelUsageIndex, 0, MultiplierOptions.Count - 1);
        RecordServerReplays = p.RecordServerReplays;
        TrackRotation.Clear();
        foreach (var t in p.Tracks) TrackRotation.Add(t);
        PresetNameInput = p.Name;
        _context.StatusMessage = $"Preset loaded: {p.Name}";
    }

    [RelayCommand]
    private void DeletePreset()
    {
        if (string.IsNullOrWhiteSpace(SelectedPresetName))
        {
            return;
        }

        var map = ReadPresets();
        if (map.Remove(SelectedPresetName))
        {
            Directory.CreateDirectory(LauncherSettingsStore.AppDataDirectory);
            File.WriteAllText(PresetsFilePath, JsonSerializer.Serialize(map.Values.ToList(), new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            var removed = SelectedPresetName;
            SelectedPresetName = null;
            LoadPresetNames();
            _context.StatusMessage = $"Preset deleted: {removed}";
        }
    }

    [RelayCommand]
    private void OpenCompanionLogs()
    {
        try
        {
            var dir = LauncherSettingsStore.CompanionLogsDirectory;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _context.StatusMessage = ex.Message;
        }
    }

    public void Dispose()
    {
        _statusTimer.Stop();
        _builtInCompanion.Dispose();
    }
}
