using System.Globalization;
using Rf1Launcher.Core.Profiles;

namespace Rf1Launcher.Core.Graphics;

/// <summary>
/// Applies Low / Medium / High / Ultra graphics presets directly in-place to the active
/// <c>UserData\&lt;Player&gt;\&lt;Player&gt;.PLR</c> and root <c>Config.ini</c> without creating a new profile.
/// Enforces minimum DX8 (<c>ShaderLevel >= 2</c> in rFactor 1: 0=Auto, 1=DX7, 2=DX8, 3=DX9),
/// RFE Weather Plugin compliance, <c>Extra Stats="1"</c>, post-write read-back verification,
/// and one-time <c>.bak</c> backups.
/// </summary>
public sealed class InPlaceGraphicsPresetService
{
    public const int MinShaderLevel = 2; // rFactor 1: 0=Auto, 1=DX7 (forbidden), 2=DX8 (minimum), 3=DX9.
    private const int MinConfigDetail = 1;
    private const int MinSpecialFx = 2;
    private const int MinRaindropFlow = 1;
    private const int MinRainsprayFlow = 1;
    private const int MinCloudBlend = 1;
    private const int MinTextureDetail = 1;
    private const int MinTrackDetail = 1;
    private const int MinOpponentDetail = 1;

    private static readonly IReadOnlyList<GraphicsQualityPresetDefinition> Definitions =
    [
        new(
            GraphicsQualityPreset.Low,
            DisplayNameTr: "Düşük (RFE Güvenli / DX8+)",
            DisplayNameEn: "Low (RFE Safe / DX8+)",
            DescriptionTr: "DX8 shader (ShaderLevel=2), RFE yağmur/sprey/bulut efektleri açık, derin FPS optimizasyonu.",
            DescriptionEn: "DX8 shader (ShaderLevel=2), RFE rain/spray/cloud effects enabled, deep FPS optimization.",
            ShaderLevel: 2,
            ObjDetail: 1,
            TexDetail: 1,
            Fsaa: 0,
            GraphicOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "1",
                ["Player Detail"] = "1",
                ["Opponent Detail"] = "1",
                ["Texture Detail"] = "1",
                ["Texture Filter"] = "1",
                ["Mipmap LOD Bias"] = "0.50000",
                ["Special FX"] = "2",
                ["Shadows"] = "1",
                ["Shadow Updates"] = "1",
                ["Shadow Blur"] = "0",
                ["Shadows In TV Cockpit"] = "0",
                ["Pitcrew Detail"] = "0",
                ["Sky Update Frames"] = "300",
                ["Max Visible Vehicles"] = "14",
                ["Extra Visible Vehicles"] = "16",
                ["Rearview"] = "2",
                ["Virtual Rearview In Cockpit"] = "0",
                ["Rearview Particles"] = "0",
                ["Rearview Cull"] = "1",
                ["Rearview_Back_Clip"] = "120.00000",
                ["Self In Cockpit Rearview"] = "0",
                ["Self In TV Rearview"] = "0",
                ["Load Opponent Cockpits"] = "0",
                ["Garage Detail"] = "0.10000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "4",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "0",
                ["Low Detail UI"] = "1",
                ["Groove"] = "1",
                ["Cloud Blend"] = "1",
                ["Raindrop Flow"] = "1",
                ["Rainspray Flow"] = "1",
                ["Engine Emitter Flow"] = "0",
                ["Tire Emitter Flow"] = "0",
                ["Smoke Flow"] = "0",
                ["Spark Flow"] = "0"
            },
            GameOptions: CreateRequiredGameOptions(),
            SoundOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "24",
                ["Sound Detail"] = "1"
            }),

        new(
            GraphicsQualityPreset.Medium,
            DisplayNameTr: "Orta",
            DisplayNameEn: "Medium",
            DescriptionTr: "DX9 shader (ShaderLevel=3), dengeli pist/araç detayı ve tam RFE uyumu.",
            DescriptionEn: "DX9 shader (ShaderLevel=3), balanced track/car detail and full RFE compliance.",
            ShaderLevel: 3,
            ObjDetail: 1,
            TexDetail: 1,
            Fsaa: 0,
            GraphicOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "2",
                ["Player Detail"] = "2",
                ["Opponent Detail"] = "2",
                ["Texture Detail"] = "2",
                ["Texture Filter"] = "2",
                ["Mipmap LOD Bias"] = "0.00000",
                ["Special FX"] = "2",
                ["Shadows"] = "2",
                ["Shadow Updates"] = "4",
                ["Shadow Blur"] = "1",
                ["Shadows In TV Cockpit"] = "1",
                ["Pitcrew Detail"] = "1",
                ["Sky Update Frames"] = "200",
                ["Max Visible Vehicles"] = "18",
                ["Rearview"] = "2",
                ["Virtual Rearview In Cockpit"] = "0",
                ["Rearview Particles"] = "0",
                ["Rearview Cull"] = "1",
                ["Rearview_Back_Clip"] = "200.00000",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "0.35000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "6",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "1",
                ["Low Detail UI"] = "0",
                ["Groove"] = "1",
                ["Cloud Blend"] = "1",
                ["Raindrop Flow"] = "1",
                ["Rainspray Flow"] = "1",
                ["Engine Emitter Flow"] = "0",
                ["Tire Emitter Flow"] = "0",
                ["Smoke Flow"] = "0",
                ["Spark Flow"] = "0"
            },
            GameOptions: CreateRequiredGameOptions(),
            SoundOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "32",
                ["Sound Detail"] = "2"
            }),

        new(
            GraphicsQualityPreset.High,
            DisplayNameTr: "Yüksek",
            DisplayNameEn: "High",
            DescriptionTr: "DX9 shader (ShaderLevel=3), 8x AF, FSAA Lv1, tam 22 araç grid ve RFE yağmur/sprey.",
            DescriptionEn: "DX9 shader (ShaderLevel=3), 8x AF, FSAA Lv1, full 22-car grid and RFE rain/spray.",
            ShaderLevel: 3,
            ObjDetail: 1,
            TexDetail: 1,
            Fsaa: 32,
            GraphicOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "3",
                ["Player Detail"] = "3",
                ["Opponent Detail"] = "2",
                ["Texture Detail"] = "3",
                ["Texture Filter"] = "4",
                ["Special FX"] = "3",
                ["Shadows"] = "3",
                ["Shadow Blur"] = "2",
                ["Shadows In TV Cockpit"] = "1",
                ["Pitcrew Detail"] = "1",
                ["Max Visible Vehicles"] = "22",
                ["Rearview"] = "2",
                ["Rearview Particles"] = "1",
                ["Rearview Cull"] = "1",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "0.60000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "10",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "1",
                ["Low Detail UI"] = "0",
                ["Groove"] = "1",
                ["Cloud Blend"] = "1",
                ["Raindrop Flow"] = "3",
                ["Rainspray Flow"] = "3",
                ["Engine Emitter Flow"] = "1",
                ["Tire Emitter Flow"] = "1",
                ["Spark Flow"] = "1"
            },
            GameOptions: CreateRequiredGameOptions(),
            SoundOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "32",
                ["Sound Detail"] = "2"
            }),

        new(
            GraphicsQualityPreset.Ultra,
            DisplayNameTr: "Ultra",
            DisplayNameEn: "Ultra",
            DescriptionTr: "DX9 shader (ShaderLevel=3), 16x AF, FSAA Lv3, sıkıştırılmamış dokular ve maksimum RFE efektleri.",
            DescriptionEn: "DX9 shader (ShaderLevel=3), 16x AF, FSAA Lv3, uncompressed textures and max RFE effects.",
            ShaderLevel: 3,
            ObjDetail: 1,
            TexDetail: 1,
            Fsaa: 34,
            GraphicOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "3",
                ["Player Detail"] = "3",
                ["Opponent Detail"] = "3",
                ["Texture Detail"] = "3",
                ["Texture Filter"] = "5",
                ["Special FX"] = "4",
                ["Shadows"] = "4",
                ["Shadow Blur"] = "3",
                ["Shadows In TV Cockpit"] = "1",
                ["Pitcrew Detail"] = "2",
                ["Max Visible Vehicles"] = "24",
                ["Rearview"] = "1",
                ["Rearview Particles"] = "1",
                ["Rearview Cull"] = "0",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "1.00000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "16",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "0",
                ["UI Background Animation"] = "1",
                ["Low Detail UI"] = "0",
                ["Groove"] = "1",
                ["Cloud Blend"] = "1",
                ["Raindrop Flow"] = "3",
                ["Rainspray Flow"] = "3",
                ["Engine Emitter Flow"] = "1",
                ["Tire Emitter Flow"] = "1",
                ["Spark Flow"] = "3"
            },
            GameOptions: CreateRequiredGameOptions(),
            SoundOptions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "64",
                ["Sound Detail"] = "2"
            })
    ];

    private static readonly IReadOnlyDictionary<GraphicsQualityPreset, GraphicsQualityPresetDefinition> DefinitionsByPreset =
        Definitions.ToDictionary(d => d.Preset);

    private static IReadOnlyDictionary<string, string> CreateRequiredGameOptions() =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Extra Stats"] = "1"
        };

    public static IReadOnlyList<GraphicsQualityPresetDefinition> GetAllPresets() => Definitions;

    public static GraphicsQualityPresetDefinition GetDefinition(GraphicsQualityPreset preset)
    {
        if (!DefinitionsByPreset.TryGetValue(preset, out var definition))
        {
            throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported graphics quality preset.");
        }

        return definition;
    }

    /// <summary>
    /// Programmatically validates a preset definition against DX8+ (no DX7), RFE Weather Plugin
    /// minimum rendering requirements, and <c>Extra Stats="1"</c>.
    /// </summary>
    public static GraphicsPresetValidationResult ValidatePreset(GraphicsQualityPresetDefinition preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var violations = new List<string>();

        if (preset.ShaderLevel < MinShaderLevel)
        {
            violations.Add($"ShaderLevel={preset.ShaderLevel} is forbidden (DX7 is disabled; minimum is {MinShaderLevel} / DX8).");
        }

        if (preset.ObjDetail < MinConfigDetail)
        {
            violations.Add($"ObjDetail={preset.ObjDetail} must be >= {MinConfigDetail} for RFE Weather Plugin.");
        }

        if (preset.TexDetail < MinConfigDetail)
        {
            violations.Add($"TexDetail={preset.TexDetail} must be >= {MinConfigDetail} for RFE Weather Plugin.");
        }

        CheckMinIntOption(preset.GraphicOptions, "Special FX", MinSpecialFx, violations);
        CheckMinIntOption(preset.GraphicOptions, "Raindrop Flow", MinRaindropFlow, violations);
        CheckMinIntOption(preset.GraphicOptions, "Rainspray Flow", MinRainsprayFlow, violations);
        CheckMinIntOption(preset.GraphicOptions, "Cloud Blend", MinCloudBlend, violations);
        CheckMinIntOption(preset.GraphicOptions, "Texture Detail", MinTextureDetail, violations);
        CheckMinIntOption(preset.GraphicOptions, "Track Detail", MinTrackDetail, violations);
        CheckMinIntOption(preset.GraphicOptions, "Opponent Detail", MinOpponentDetail, violations);

        if (!preset.GraphicOptions.TryGetValue("Auto Detail Framerate", out var autoFps) ||
            !string.Equals(autoFps.Trim(), "0", StringComparison.Ordinal))
        {
            violations.Add($"[ Graphic Options ] 'Auto Detail Framerate' must be \"0\" so RFE weather effects are never auto-downgraded (actual: '{autoFps ?? "<missing>"}').");
        }

        if (!preset.GraphicOptions.TryGetValue("Headlights On Cars", out var headlights) ||
            !string.Equals(headlights.Trim(), "1", StringComparison.Ordinal))
        {
            violations.Add($"[ Graphic Options ] 'Headlights On Cars' must be \"1\" (actual: '{headlights ?? "<missing>"}').");
        }

        if (!preset.GameOptions.TryGetValue("Extra Stats", out var extraStats) ||
            !string.Equals(extraStats.Trim(), "1", StringComparison.Ordinal))
        {
            violations.Add("[ Game Options ] Extra Stats must be \"1\" so SimResults XML logs capture full stats.");
        }

        return new GraphicsPresetValidationResult(violations.Count == 0, violations);
    }

    /// <summary>
    /// Inspects the current <c>Config.ini</c> and active <c>&lt;Player&gt;.PLR</c> state.
    /// </summary>
    public CurrentGraphicsState InspectCurrentState(string gameDir, string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        var rootDir = Path.GetFullPath(gameDir);
        var configPath = Path.Combine(rootDir, "Config.ini");
        var plrPath = ResolvePlrPath(rootDir, profileName);

        int? shaderLevel = null;
        if (File.Exists(configPath))
        {
            var configLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(configPath);
            if (TryReadKeyInSection(configLines, "COMPONENTS", "ShaderLevel", out var rawShader) &&
                int.TryParse(rawShader, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                shaderLevel = parsed;
            }
        }

        var hasExtraStats = false;
        if (File.Exists(plrPath))
        {
            var plrLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(plrPath);
            if (TryReadKeyInSection(plrLines, "Game Options", "Extra Stats", out var rawExtra))
            {
                hasExtraStats = string.Equals(rawExtra.Trim(), "1", StringComparison.Ordinal);
            }
        }

        var configBak = configPath + ".bak";
        var plrBak = plrPath + ".bak";

        return new CurrentGraphicsState(
            ProfileName: profileName.Trim(),
            PlrPath: plrPath,
            ConfigIniPath: configPath,
            ShaderLevel: shaderLevel,
            IsDx7: shaderLevel is 0 or 1,
            HasExtraStats: hasExtraStats,
            BackupStatus: new GraphicsBackupStatus(
                ConfigIniBackupExists: File.Exists(configBak),
                PlrBackupExists: File.Exists(plrBak),
                ConfigIniBackupPath: configBak,
                PlrBackupPath: plrBak));
    }

    /// <summary>
    /// Applies the requested preset in-place to the existing active <c>UserData\&lt;Player&gt;\&lt;Player&gt;.PLR</c>
    /// and root <c>Config.ini</c>. Creates one-time <c>.bak</c> backups before first modification.
    /// </summary>
    public GraphicsApplyResult ApplyPreset(string gameDir, string profileName, GraphicsQualityPreset preset)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
        if (!Enum.IsDefined(preset))
        {
            throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported graphics quality preset.");
        }

        var definition = GetDefinition(preset);
        var validation = ValidatePreset(definition);
        if (!validation.IsCompliant)
        {
            throw new InvalidOperationException(
                $"Preset '{preset}' failed compliance validation: {string.Join("; ", validation.Violations)}");
        }

        var rootDir = Path.GetFullPath(gameDir);
        var trimmedProfile = profileName.Trim();
        var plrPath = ResolvePlrPath(rootDir, trimmedProfile);
        if (!File.Exists(plrPath))
        {
            throw new FileNotFoundException(
                $"Active driver profile PLR file was not found at '{plrPath}'. In-place preset requires an existing profile.",
                plrPath);
        }

        var configPath = Path.Combine(rootDir, "Config.ini");
        var plrBackupPath = plrPath + ".bak";
        var configBackupPath = configPath + ".bak";

        var createdPlrBackup = CreateOneTimeBackup(plrPath, plrBackupPath);
        var createdConfigBackup = File.Exists(configPath) && CreateOneTimeBackup(configPath, configBackupPath);

        // Clear ReadOnly attributes so writes never fail or get skipped silently.
        EnsureWritable(configPath);
        EnsureWritable(plrPath);

        // Read existing Config.ini and guard against Auto (0) / DX7 (1) and duplicate ShaderLevel lines.
        var configLines = File.Exists(configPath)
            ? ProfileIniCodec.ReadAllLinesLegacyAnsi(configPath).ToList()
            : new List<string>();

        int? previousShaderLevel = null;
        if (TryReadKeyInSection(configLines, "COMPONENTS", "ShaderLevel", out var rawShader) &&
            int.TryParse(rawShader, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedShader))
        {
            previousShaderLevel = parsedShader;
        }

        RemoveDuplicateKeysInSection(configLines, "COMPONENTS", "ShaderLevel");

        var effectiveShaderLevel = Math.Max(MinShaderLevel, definition.ShaderLevel);
        var configUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ShaderLevel"] = effectiveShaderLevel.ToString(CultureInfo.InvariantCulture),
            ["ObjDetail"] = Math.Max(MinConfigDetail, definition.ObjDetail).ToString(CultureInfo.InvariantCulture),
            ["TexDetail"] = Math.Max(MinConfigDetail, definition.TexDetail).ToString(CultureInfo.InvariantCulture),
            ["FSAA"] = definition.Fsaa.ToString(CultureInfo.InvariantCulture)
        };

        ProfileIniCodec.UpdateKeysInSection(configLines, "[COMPONENTS]", configUpdates, quoteValues: false, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(configPath, configLines);

        // Post-write read-back assertion: verify Config.ini on disk actually has ShaderLevel >= 2 (DX8+).
        var verifiedLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(configPath);
        if (!TryReadKeyInSection(verifiedLines, "COMPONENTS", "ShaderLevel", out var verifiedRawShader) ||
            !int.TryParse(verifiedRawShader, NumberStyles.Integer, CultureInfo.InvariantCulture, out var verifiedShaderLevel) ||
            verifiedShaderLevel < MinShaderLevel)
        {
            throw new InvalidOperationException(
                $"Post-write verification failed for '{configPath}': expected ShaderLevel >= {MinShaderLevel} (DX8+), but read '{verifiedRawShader}'.");
        }

        // Update active .PLR graphics & game options in-place (never overwrite FFB/steering/audio/seat settings)
        var plrLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(plrPath).ToList();
        ProfileIniCodec.UpdateKeysInSection(plrLines, "[ Graphic Options ]", definition.GraphicOptions, quoteValues: true, insertMissing: true);
        ProfileIniCodec.UpdateKeysInSection(plrLines, "[ Game Options ]", definition.GameOptions, quoteValues: true, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(plrPath, plrLines);

        return new GraphicsApplyResult(
            Preset: preset,
            ProfileName: trimmedProfile,
            PlrPath: plrPath,
            ConfigIniPath: configPath,
            PlrBackupPath: plrBackupPath,
            ConfigIniBackupPath: configBackupPath,
            CreatedPlrBackup: createdPlrBackup,
            CreatedConfigIniBackup: createdConfigBackup,
            AppliedShaderLevel: verifiedShaderLevel,
            PreviousShaderLevel: previousShaderLevel,
            UpgradedFromDx7: previousShaderLevel is 0 or 1);
    }

    /// <summary>
    /// Restores <c>Config.ini</c> and/or <c>&lt;Player&gt;.PLR</c> from their one-time <c>.bak</c> backups if present.
    /// </summary>
    public GraphicsRestoreResult RestoreBackup(string gameDir, string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        var rootDir = Path.GetFullPath(gameDir);
        var configPath = Path.Combine(rootDir, "Config.ini");
        var plrPath = ResolvePlrPath(rootDir, profileName.Trim());
        var configBak = configPath + ".bak";
        var plrBak = plrPath + ".bak";

        var restoredConfig = false;
        if (File.Exists(configBak))
        {
            File.Copy(configBak, configPath, overwrite: true);
            restoredConfig = true;
        }

        var restoredPlr = false;
        if (File.Exists(plrBak))
        {
            var plrDir = Path.GetDirectoryName(plrPath);
            if (!string.IsNullOrEmpty(plrDir))
            {
                Directory.CreateDirectory(plrDir);
            }

            File.Copy(plrBak, plrPath, overwrite: true);
            restoredPlr = true;
        }

        return new GraphicsRestoreResult(restoredConfig, restoredPlr, configPath, plrPath);
    }

    private static string ResolvePlrPath(string rootDir, string profileName)
    {
        var profileDir = Path.Combine(rootDir, "UserData", profileName);
        var defaultPath = Path.Combine(profileDir, $"{profileName}.PLR");
        if (!Directory.Exists(profileDir))
        {
            return defaultPath;
        }

        var matching = Directory.EnumerateFiles(profileDir, "*.plr", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), profileName, StringComparison.OrdinalIgnoreCase));

        return matching ?? defaultPath;
    }

    private static void EnsureWritable(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
    }

    private static void RemoveDuplicateKeysInSection(List<string> lines, string sectionName, string targetKey)
    {
        var inTargetSection = false;
        var seenFirst = false;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (ProfileIniCodec.IsSectionHeader(trimmed))
            {
                if (inTargetSection)
                {
                    break;
                }

                inTargetSection = string.Equals(
                    ProfileIniCodec.NormalizeSectionName(trimmed),
                    sectionName,
                    StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inTargetSection)
            {
                continue;
            }

            if (ProfileIniCodec.TryReadKeyValue(lines[i], out var key, out _) &&
                string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase))
            {
                if (!seenFirst)
                {
                    seenFirst = true;
                }
                else
                {
                    lines.RemoveAt(i);
                    i--;
                }
            }
        }
    }

    private static bool CreateOneTimeBackup(string sourcePath, string backupPath)
    {
        if (!File.Exists(sourcePath) || File.Exists(backupPath))
        {
            return false;
        }

        File.Copy(sourcePath, backupPath, overwrite: false);
        return true;
    }

    private static void CheckMinIntOption(
        IReadOnlyDictionary<string, string> options,
        string key,
        int minValue,
        List<string> violations)
    {
        if (!options.TryGetValue(key, out var rawValue) ||
            !int.TryParse(rawValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ||
            parsed < minValue)
        {
            violations.Add($"[ Graphic Options ] '{key}' must be >= {minValue} for RFE Weather Plugin (actual: '{rawValue ?? "<missing>"}').");
        }
    }

    private static bool TryReadKeyInSection(IReadOnlyList<string> lines, string sectionName, string targetKey, out string value)
    {
        value = string.Empty;
        var inTargetSection = false;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (ProfileIniCodec.IsSectionHeader(trimmed))
            {
                if (inTargetSection)
                {
                    break;
                }

                inTargetSection = string.Equals(
                    ProfileIniCodec.NormalizeSectionName(trimmed),
                    sectionName,
                    StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inTargetSection)
            {
                continue;
            }

            if (ProfileIniCodec.TryReadKeyValue(line, out var key, out var parsedValue) &&
                string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase))
            {
                value = parsedValue;
                return true;
            }
        }

        return false;
    }
}
