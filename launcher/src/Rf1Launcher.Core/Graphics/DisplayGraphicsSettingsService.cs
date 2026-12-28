using System.Globalization;
using Rf1Launcher.Core.Profiles;

namespace Rf1Launcher.Core.Graphics;

public sealed record DisplayConfigSettings(
    bool ConfigExists,
    string ConfigIniPath,
    bool WindowedMode,
    bool VSync,
    bool WidescreenUI,
    int ShaderLevel,
    int Fsaa,
    int VideoRefresh,
    int? VideoMode);

public sealed record PlrGraphicsSettings(
    bool PlrExists,
    string ProfileName,
    string PlrPath,
    int TrackDetail,
    int PlayerDetail,
    int OpponentDetail,
    int TextureDetail,
    int TextureFilter,
    int SpecialFx,
    int Shadows,
    int ShadowBlur,
    int Rearview,
    int MaxVisibleVehicles,
    int VerticalFovAngle,
    int MaxFramerate);

public sealed record PlrDifficultySettings(
    bool PlrExists,
    string ProfileName,
    int TractionControl,     // Throttle Control: 0..3
    int AntilockBrakes,      // Antilock Brakes: 0..2
    int StabilityControl,    // Stability Control: 0..2
    int SteeringHelp,        // Steering Help: 0..3
    int BrakeHelp,           // Brake Help: 0..2
    int ShiftMode,           // Shift Mode: 0..3
    bool OppositeLock,
    bool SpinRecovery,
    bool AutoClutch,
    bool AutoPit,
    bool Invulnerability,
    int AiDriverStrength,    // QUICK AI Driver Strength: 70..120
    int DamageMultiplier);   // QUICK Damage Multiplier: 0..100

/// <summary>
/// Lossless two-way reader/writer for rFactor 1 display settings (<c>Config.ini</c>)
/// and in-game graphics settings (<c>UserData\&lt;Driver&gt;\&lt;Driver&gt;.plr</c>).
/// Preserves ANSI encoding, CRLF line endings, inline comments, and all unrelated keys.
/// </summary>
public sealed class DisplayGraphicsSettingsService
{
    public DisplayConfigSettings ReadDisplaySettings(string gameDir)
    {
        var configPath = string.IsNullOrWhiteSpace(gameDir)
            ? string.Empty
            : Path.Combine(gameDir, "Config.ini");

        if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
        {
            return new DisplayConfigSettings(
                ConfigExists: false,
                ConfigIniPath: configPath,
                WindowedMode: false,
                VSync: false,
                WidescreenUI: true,
                ShaderLevel: 3,
                Fsaa: 0,
                VideoRefresh: 0,
                VideoMode: null);
        }

        var values = ReadSectionDictionary(configPath, "COMPONENTS");

        return new DisplayConfigSettings(
            ConfigExists: true,
            ConfigIniPath: configPath,
            WindowedMode: ParseInt(values, "WindowedMode", 0) != 0,
            VSync: ParseInt(values, "VSync", 0) != 0,
            WidescreenUI: ParseInt(values, "WidescreenUI", 1) != 0,
            ShaderLevel: ParseInt(values, "ShaderLevel", 3),
            Fsaa: ParseInt(values, "FSAA", 0),
            VideoRefresh: ParseInt(values, "VideoRefresh", 0),
            VideoMode: TryParseInt(values, "VideoMode"));
    }

    public void WriteDisplaySettings(string gameDir, DisplayConfigSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var configPath = Path.Combine(gameDir, "Config.ini");
        if (!File.Exists(configPath))
        {
            throw new FileNotFoundException("Config.ini not found.", configPath);
        }

        var safeShaderLevel = Math.Max(InPlaceGraphicsPresetService.MinShaderLevel, settings.ShaderLevel);
        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(configPath).ToList();
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["WindowedMode"] = settings.WindowedMode ? "1" : "0",
            ["VSync"] = settings.VSync ? "1" : "0",
            ["WidescreenUI"] = settings.WidescreenUI ? "1" : "0",
            ["ShaderLevel"] = safeShaderLevel.ToString(CultureInfo.InvariantCulture),
            ["FSAA"] = settings.Fsaa.ToString(CultureInfo.InvariantCulture),
            ["VideoRefresh"] = settings.VideoRefresh.ToString(CultureInfo.InvariantCulture)
        };

        ProfileIniCodec.UpdateKeysInSection(lines, "[COMPONENTS]", updates, quoteValues: false, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(configPath, lines);
    }

    public PlrGraphicsSettings ReadPlrGraphicsSettings(string gameDir, string profileName)
    {
        var plrPath = ResolvePlrPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(plrPath) || !File.Exists(plrPath))
        {
            return new PlrGraphicsSettings(
                PlrExists: false,
                ProfileName: profileName ?? string.Empty,
                PlrPath: plrPath,
                TrackDetail: 2,
                PlayerDetail: 2,
                OpponentDetail: 2,
                TextureDetail: 2,
                TextureFilter: 2,
                SpecialFx: 2,
                Shadows: 2,
                ShadowBlur: 1,
                Rearview: 1,
                MaxVisibleVehicles: 18,
                VerticalFovAngle: 34,
                MaxFramerate: 0);
        }

        var values = ReadSectionDictionary(plrPath, "Graphic Options");

        return new PlrGraphicsSettings(
            PlrExists: true,
            ProfileName: profileName,
            PlrPath: plrPath,
            TrackDetail: Clamp(ParseInt(values, "Track Detail", 2), 0, 3),
            PlayerDetail: Clamp(ParseInt(values, "Player Detail", 2), 0, 3),
            OpponentDetail: Clamp(ParseInt(values, "Opponent Detail", 2), 0, 3),
            TextureDetail: Clamp(ParseInt(values, "Texture Detail", 2), 0, 3),
            TextureFilter: Clamp(ParseInt(values, "Texture Filter", 1), 0, 5),
            SpecialFx: Clamp(ParseInt(values, "Special FX", 2), 0, 4),
            Shadows: Clamp(ParseInt(values, "Shadows", 2), 0, 4),
            ShadowBlur: Clamp(ParseInt(values, "Shadow Blur", 1), 0, 3),
            Rearview: Clamp(ParseInt(values, "Rearview", 1), 0, 3),
            MaxVisibleVehicles: Clamp(ParseInt(values, "Max Visible Vehicles", 16), 4, 64),
            VerticalFovAngle: Clamp(ParseInt(values, "Vertical FOV Angle", 34), 10, 120),
            MaxFramerate: Math.Max(0, ParseInt(values, "Max Framerate", 0)));
    }

    public void WritePlrGraphicsSettings(string gameDir, string profileName, PlrGraphicsSettings settings)
    {
        var plrPath = ResolvePlrPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(plrPath) || !File.Exists(plrPath))
        {
            throw new FileNotFoundException("Driver .plr file not found.", plrPath);
        }

        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(plrPath).ToList();
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Track Detail"] = Clamp(settings.TrackDetail, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Player Detail"] = Clamp(settings.PlayerDetail, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Opponent Detail"] = Clamp(settings.OpponentDetail, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Texture Detail"] = Clamp(settings.TextureDetail, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Texture Filter"] = Clamp(settings.TextureFilter, 0, 5).ToString(CultureInfo.InvariantCulture),
            ["Special FX"] = Clamp(settings.SpecialFx, 0, 4).ToString(CultureInfo.InvariantCulture),
            ["Shadows"] = Clamp(settings.Shadows, 0, 4).ToString(CultureInfo.InvariantCulture),
            ["Shadow Blur"] = Clamp(settings.ShadowBlur, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Rearview"] = Clamp(settings.Rearview, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Max Visible Vehicles"] = Clamp(settings.MaxVisibleVehicles, 4, 64).ToString(CultureInfo.InvariantCulture),
            ["Vertical FOV Angle"] = Clamp(settings.VerticalFovAngle, 10, 120).ToString(CultureInfo.InvariantCulture),
            ["Max Framerate"] = Math.Max(0, settings.MaxFramerate).ToString(CultureInfo.InvariantCulture)
        };

        ProfileIniCodec.UpdateKeysInSection(lines, "[ Graphic Options ]", updates, quoteValues: true, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(plrPath, lines);
    }

    public PlrDifficultySettings ReadDifficultySettings(string gameDir, string profileName)
    {
        var plrPath = ResolvePlrPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(plrPath) || !File.Exists(plrPath))
        {
            return new PlrDifficultySettings(
                PlrExists: false,
                ProfileName: profileName ?? string.Empty,
                TractionControl: 0,
                AntilockBrakes: 0,
                StabilityControl: 0,
                SteeringHelp: 0,
                BrakeHelp: 0,
                ShiftMode: 0,
                OppositeLock: false,
                SpinRecovery: false,
                AutoClutch: true,
                AutoPit: false,
                Invulnerability: false,
                AiDriverStrength: 95,
                DamageMultiplier: 50);
        }

        var aids = ReadSectionDictionary(plrPath, "DRIVING AIDS");
        var game = ReadSectionDictionary(plrPath, "Game Options");

        return new PlrDifficultySettings(
            PlrExists: true,
            ProfileName: profileName,
            TractionControl: Clamp(ParseInt(aids, "Throttle Control", 0), 0, 3),
            AntilockBrakes: Clamp(ParseInt(aids, "Antilock Brakes", 0), 0, 2),
            StabilityControl: Clamp(ParseInt(aids, "Stability Control", 0), 0, 2),
            SteeringHelp: Clamp(ParseInt(aids, "Steering Help", 0), 0, 3),
            BrakeHelp: Clamp(ParseInt(aids, "Brake Help", 0), 0, 2),
            ShiftMode: Clamp(ParseInt(aids, "Shift Mode", 0), 0, 3),
            OppositeLock: ParseInt(aids, "Opposite Lock", 0) != 0,
            SpinRecovery: ParseInt(aids, "Spin Recovery", 0) != 0,
            AutoClutch: ParseInt(aids, "Auto Clutch", 1) != 0,
            AutoPit: ParseInt(aids, "Autopit", 0) != 0,
            Invulnerability: ParseInt(aids, "Invulnerability", 0) != 0,
            AiDriverStrength: Clamp(ParseInt(game, "QUICK AI Driver Strength", 95), 70, 120),
            DamageMultiplier: Clamp(ParseInt(game, "QUICK Damage Multiplier", 50), 0, 100));
    }

    public void WriteDifficultySettings(string gameDir, string profileName, PlrDifficultySettings settings)
    {
        var plrPath = ResolvePlrPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(plrPath) || !File.Exists(plrPath))
        {
            throw new FileNotFoundException("Driver .plr file not found.", plrPath);
        }

        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(plrPath).ToList();

        var aidsUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Throttle Control"] = Clamp(settings.TractionControl, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Antilock Brakes"] = Clamp(settings.AntilockBrakes, 0, 2).ToString(CultureInfo.InvariantCulture),
            ["Stability Control"] = Clamp(settings.StabilityControl, 0, 2).ToString(CultureInfo.InvariantCulture),
            ["Steering Help"] = Clamp(settings.SteeringHelp, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Brake Help"] = Clamp(settings.BrakeHelp, 0, 2).ToString(CultureInfo.InvariantCulture),
            ["Shift Mode"] = Clamp(settings.ShiftMode, 0, 3).ToString(CultureInfo.InvariantCulture),
            ["Opposite Lock"] = settings.OppositeLock ? "1" : "0",
            ["Spin Recovery"] = settings.SpinRecovery ? "1" : "0",
            ["Auto Clutch"] = settings.AutoClutch ? "1" : "0",
            ["Autopit"] = settings.AutoPit ? "1" : "0",
            ["Invulnerability"] = settings.Invulnerability ? "1" : "0"
        };

        var gameUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["QUICK AI Driver Strength"] = Clamp(settings.AiDriverStrength, 70, 120).ToString(CultureInfo.InvariantCulture),
            ["QUICK Damage Multiplier"] = Clamp(settings.DamageMultiplier, 0, 100).ToString(CultureInfo.InvariantCulture)
        };

        ProfileIniCodec.UpdateKeysInSection(lines, "[ DRIVING AIDS ]", aidsUpdates, quoteValues: true, insertMissing: true);
        ProfileIniCodec.UpdateKeysInSection(lines, "[ Game Options ]", gameUpdates, quoteValues: true, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(plrPath, lines);
    }

    public static string ResolvePlrPath(string gameDir, string? profileName)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || string.IsNullOrWhiteSpace(profileName))
        {
            return string.Empty;
        }

        return Path.Combine(gameDir, "UserData", profileName.Trim(), $"{profileName.Trim()}.plr");
    }

    private static Dictionary<string, string> ReadSectionDictionary(string filePath, string targetSection)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(filePath);
        var normalizedTarget = ProfileIniCodec.NormalizeSectionName(targetSection);
        var inSection = false;

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            if (ProfileIniCodec.IsSectionHeader(trimmed))
            {
                var current = ProfileIniCodec.NormalizeSectionName(trimmed);
                if (inSection)
                {
                    break;
                }

                inSection = string.Equals(current, normalizedTarget, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inSection && ProfileIniCodec.TryReadKeyValue(rawLine, out var key, out var val))
            {
                result[key] = val;
            }
        }

        return result;
    }

    private static int ParseInt(IReadOnlyDictionary<string, string> values, string key, int fallback) =>
        TryParseInt(values, key) ?? fallback;

    private static int? TryParseInt(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        if (double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dbl))
        {
            return (int)Math.Round(dbl);
        }

        return null;
    }

    private static int Clamp(int value, int min, int max) =>
        value < min ? min : (value > max ? max : value);
}
