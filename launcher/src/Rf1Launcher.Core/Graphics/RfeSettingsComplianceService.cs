using System.Globalization;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Profiles;

namespace Rf1Launcher.Core.Graphics;

/// <summary>
/// Result of inspecting a player's local <c>Config.ini</c>, active <c>.PLR</c>, and RFE config files
/// for RFE Weather Plugin compliance. Strictly non-destructive: <see cref="ShouldAutoKick"/> is always <see langword="false"/>.
/// </summary>
public sealed record RfeComplianceReport(
    string DriverName,
    DateTimeOffset TimestampUtc,
    bool IsCompliant,
    IReadOnlyList<RfeSettingMismatch> Mismatches,
    IReadOnlyList<AdminAlertRecord> Alerts)
{
    /// <summary>
    /// RFE performance/visual mismatches NEVER trigger an automatic kick; kick/ban decisions remain strictly manual for the server admin.
    /// </summary>
    public bool ShouldAutoKick => false;
}

/// <summary>
/// Evaluates a driver's <c>Config.ini</c> and <c>&lt;Driver&gt;.PLR</c> against recommended RFE Weather Plugin &amp; DX8+ rules,
/// logs structured mismatches, and emits non-destructive server admin alerts instead of auto-kicking players.
/// </summary>
public sealed class RfeSettingsComplianceService
{
    public const int MinShaderLevel = InPlaceGraphicsPresetService.MinShaderLevel; // 2 = DX8, 3 = DX9 (0/1 forbidden)
    public const int MinObjDetail = 1;
    public const int MinTexDetail = 1;
    public const int MinSpecialFx = 2;
    public const int MinRaindropFlow = 1;
    public const int MinRainsprayFlow = 1;
    public const int MinCloudBlend = 1;
    public const int MinTextureDetail = 1;
    public const int MinTrackDetail = 1;
    public const int MinOpponentDetail = 1;

    private readonly TimeProvider _timeProvider;

    public RfeSettingsComplianceService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Inspects <c>Config.ini</c>, <c>UserData\&lt;Driver&gt;\&lt;Driver&gt;.plr</c>, and <c>Plugins\RFE\Config\rfeweather.ini</c>.
    /// Players using any recommended <see cref="InPlaceGraphicsPresetService"/> preset (Low/Medium/High/Ultra)
    /// produce zero mismatches; harmless performance tweaks (Shadows, FSAA, Rearview, Pitcrew, Smoke/Spark Flow, etc.)
    /// are never flagged.
    /// </summary>
    public RfeComplianceReport Inspect(string gameDir, string driverProfile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var normalizedDriver = string.IsNullOrWhiteSpace(driverProfile) ? "UnknownDriver" : driverProfile.Trim();
        var nowUtc = _timeProvider.GetUtcNow();
        var fullGameDir = Path.GetFullPath(gameDir);
        var mismatches = new List<RfeSettingMismatch>();

        // 1. Inspect Config.ini [COMPONENTS] (DX8+ ShaderLevel, ObjDetail, TexDetail)
        var configPath = Path.Combine(fullGameDir, "Config.ini");
        if (File.Exists(configPath))
        {
            var components = ReadSection(configPath, "COMPONENTS");

            if (TryGetInt(components, "ShaderLevel", out var shaderLevel) && shaderLevel < MinShaderLevel)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "ShaderLevel",
                    ExpectedValue: $">= {MinShaderLevel} (DX8/DX9)",
                    ActualValue: shaderLevel == 1 ? "1 (DX7)" : shaderLevel.ToString(CultureInfo.InvariantCulture),
                    SourceFile: "Config.ini",
                    Severity: "Warning"));
            }

            if (TryGetInt(components, "ObjDetail", out var objDetail) && objDetail < MinObjDetail)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "ObjDetail",
                    ExpectedValue: $">= {MinObjDetail}",
                    ActualValue: objDetail.ToString(CultureInfo.InvariantCulture),
                    SourceFile: "Config.ini",
                    Severity: "Warning"));
            }

            if (TryGetInt(components, "TexDetail", out var texDetail) && texDetail < MinTexDetail)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "TexDetail",
                    ExpectedValue: $">= {MinTexDetail}",
                    ActualValue: texDetail.ToString(CultureInfo.InvariantCulture),
                    SourceFile: "Config.ini",
                    Severity: "Warning"));
            }
        }

        // 2. Inspect <Driver>.PLR [ Graphic Options ] & [ Game Options ]
        var plrPath = ResolvePlrPath(fullGameDir, normalizedDriver);
        if (!string.IsNullOrEmpty(plrPath) && File.Exists(plrPath))
        {
            var plrFileName = Path.GetFileName(plrPath);
            var graphicOptions = ReadSection(plrPath, "Graphic Options");
            var gameOptions = ReadSection(plrPath, "Game Options");

            CheckMinPlrSetting(graphicOptions, "Special FX", MinSpecialFx, plrFileName, mismatches);
            CheckMinPlrSetting(graphicOptions, "Raindrop Flow", MinRaindropFlow, plrFileName, mismatches);
            CheckMinPlrSetting(graphicOptions, "Rainspray Flow", MinRainsprayFlow, plrFileName, mismatches);
            CheckMinPlrSetting(graphicOptions, "Cloud Blend", MinCloudBlend, plrFileName, mismatches);
            CheckMinPlrSetting(graphicOptions, "Texture Detail", MinTextureDetail, plrFileName, mismatches);
            CheckMinPlrSetting(graphicOptions, "Track Detail", MinTrackDetail, plrFileName, mismatches);
            CheckMinPlrSetting(graphicOptions, "Opponent Detail", MinOpponentDetail, plrFileName, mismatches);

            if (TryGetInt(graphicOptions, "Auto Detail Framerate", out var autoDetailFps) && autoDetailFps != 0)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "Auto Detail Framerate",
                    ExpectedValue: "0",
                    ActualValue: autoDetailFps.ToString(CultureInfo.InvariantCulture),
                    SourceFile: plrFileName,
                    Severity: "Warning"));
            }

            if (TryGetInt(graphicOptions, "Headlights On Cars", out var headlights) && headlights != 1)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "Headlights On Cars",
                    ExpectedValue: "1",
                    ActualValue: headlights.ToString(CultureInfo.InvariantCulture),
                    SourceFile: plrFileName,
                    Severity: "Info"));
            }

            if (TryGetInt(gameOptions, "Extra Stats", out var extraStats) && extraStats != 1)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "Extra Stats",
                    ExpectedValue: "1",
                    ActualValue: extraStats.ToString(CultureInfo.InvariantCulture),
                    SourceFile: plrFileName,
                    Severity: "Info"));
            }
        }

        // 3. Inspect rfeweather.ini for non-zero server-side auto-kick gates or disabled UDP broadcast
        var rfeIniPath = Path.Combine(fullGameDir, "Plugins", "RFE", "Config", "rfeweather.ini");
        if (File.Exists(rfeIniPath))
        {
            var rfeGeneral = ReadSection(rfeIniPath, "GENERAL");
            if (TryGetInt(rfeGeneral, "RFEWeatherMinimumFXSettings", out var minFx) && minFx > 0)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "RFEWeatherMinimumFXSettings",
                    ExpectedValue: "0 (non-kicking)",
                    ActualValue: minFx.ToString(CultureInfo.InvariantCulture),
                    SourceFile: "Plugins/RFE/Config/rfeweather.ini",
                    Severity: "Warning"));
            }

            if (TryGetInt(rfeGeneral, "RFEWeatherMinimumShadowSettings", out var minShadow) && minShadow > 0)
            {
                mismatches.Add(new RfeSettingMismatch(
                    Parameter: "RFEWeatherMinimumShadowSettings",
                    ExpectedValue: "0 (non-kicking)",
                    ActualValue: minShadow.ToString(CultureInfo.InvariantCulture),
                    SourceFile: "Plugins/RFE/Config/rfeweather.ini",
                    Severity: "Warning"));
            }
        }

        var alerts = mismatches
            .Select(m => new AdminAlertRecord(
                AlertId: Guid.NewGuid().ToString("N")[..12],
                TimestampUtc: nowUtc,
                DriverName: normalizedDriver,
                Category: "RFE_SETTINGS",
                Parameter: m.Parameter,
                ExpectedValue: m.ExpectedValue,
                ActualValue: m.ActualValue,
                Message: RfactorAdminCommandBuilder.BuildRfeMismatchAlertMessage(
                    normalizedDriver,
                    m.Parameter,
                    m.ExpectedValue,
                    m.ActualValue),
                AutoKicked: false))
            .ToArray();

        return new RfeComplianceReport(
            DriverName: normalizedDriver,
            TimestampUtc: nowUtc,
            IsCompliant: mismatches.Count == 0,
            Mismatches: mismatches,
            Alerts: alerts);
    }

    /// <summary>
    /// Logs every mismatch in <paramref name="report"/> to both <see cref="CompanionEventLogger"/>
    /// and <see cref="AdminAlertStore"/> without kicking or blocking the player.
    /// </summary>
    public static void RecordReportToLogs(
        RfeComplianceReport report,
        string logDirectory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.IsCompliant || string.IsNullOrWhiteSpace(logDirectory))
        {
            return;
        }

        var logger = new CompanionEventLogger(logDirectory, timeProvider);
        var alertStore = new AdminAlertStore(logDirectory);

        foreach (var alert in report.Alerts)
        {
            logger.Log(
                "RFE_SETTING_MISMATCH",
                ("Driver", alert.DriverName),
                ("Parameter", alert.Parameter),
                ("Expected", alert.ExpectedValue),
                ("Actual", alert.ActualValue),
                ("AutoKicked", "false"),
                ("Action", "AdminAlertOnly"));
        }

        alertStore.AppendAlerts(report.Alerts);
    }

    private static void CheckMinPlrSetting(
        IReadOnlyDictionary<string, string> section,
        string key,
        int minValue,
        string sourceFile,
        List<RfeSettingMismatch> mismatches)
    {
        if (TryGetInt(section, key, out var actual) && actual < minValue)
        {
            mismatches.Add(new RfeSettingMismatch(
                Parameter: key,
                ExpectedValue: $">= {minValue}",
                ActualValue: actual.ToString(CultureInfo.InvariantCulture),
                SourceFile: sourceFile,
                Severity: "Warning"));
        }
    }

    private static string ResolvePlrPath(string fullGameDir, string profileName)
    {
        var profileDir = Path.Combine(fullGameDir, "UserData", profileName);
        if (!Directory.Exists(profileDir))
        {
            return string.Empty;
        }

        var matching = Directory.EnumerateFiles(profileDir, "*.plr", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), profileName, StringComparison.OrdinalIgnoreCase));

        return matching ?? Path.Combine(profileDir, $"{profileName}.plr");
    }

    private static Dictionary<string, string> ReadSection(string filePath, string targetSection)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var normalizedTarget = ProfileIniCodec.NormalizeSectionName(targetSection);
        var inSection = false;

        foreach (var rawLine in ProfileIniCodec.ReadAllLinesLegacyAnsi(filePath))
        {
            var trimmed = rawLine.Trim();
            if (ProfileIniCodec.IsSectionHeader(trimmed))
            {
                if (inSection)
                {
                    break;
                }

                inSection = string.Equals(
                    ProfileIniCodec.NormalizeSectionName(trimmed),
                    normalizedTarget,
                    StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inSection && ProfileIniCodec.TryReadKeyValue(rawLine, out var key, out var value))
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static bool TryGetInt(IReadOnlyDictionary<string, string> dict, string key, out int value)
    {
        value = 0;
        if (!dict.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>
/// Thread-safe JSON-lines persistence store for structured server admin alerts (<c>admin-alerts.jsonl</c>).
/// </summary>
public sealed class AdminAlertStore
{
    public const string AlertsFileName = "admin-alerts.jsonl";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();

    public AdminAlertStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        DirectoryPath = Path.GetFullPath(directoryPath);
    }

    public string DirectoryPath { get; }

    public string FilePath => Path.Combine(DirectoryPath, AlertsFileName);

    public void AppendAlerts(IEnumerable<AdminAlertRecord> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var lines = new List<string>();
        foreach (var alert in alerts)
        {
            if (alert is not null)
            {
                lines.Add(JsonSerializer.Serialize(alert, JsonOptions));
            }
        }

        if (lines.Count == 0)
        {
            return;
        }

        lock (_sync)
        {
            Directory.CreateDirectory(DirectoryPath);
            File.AppendAllLines(FilePath, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }

    public IReadOnlyList<AdminAlertRecord> LoadRecent(int maxCount = 200)
    {
        lock (_sync)
        {
            if (!File.Exists(FilePath))
            {
                return Array.Empty<AdminAlertRecord>();
            }

            var records = new List<AdminAlertRecord>();
            foreach (var line in File.ReadLines(FilePath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var item = JsonSerializer.Deserialize<AdminAlertRecord>(line, JsonOptions);
                    if (item is not null)
                    {
                        records.Add(item);
                    }
                }
                catch (JsonException)
                {
                    // Skip corrupted log lines safely.
                }
            }

            return records
                .OrderByDescending(r => r.TimestampUtc)
                .Take(Math.Max(1, maxCount))
                .ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            if (File.Exists(FilePath))
            {
                File.Delete(FilePath);
            }
        }
    }
}
