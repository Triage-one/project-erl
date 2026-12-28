using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Rf1Launcher.Core.Profiles;

/// <summary>
/// Creates, imports, validates, and lists rFactor 1 driver profiles under <c>UserData\&lt;Driver&gt;\</c>.
/// </summary>
public sealed class DriverProfileService
{
    public const int MaxDriverNameLength = 64;
    private const int MinimumValidPlrKeyValues = 5;
    private const int ReferenceProfileUniqueId = -13825;

    private static readonly HashSet<string> WindowsReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<string> ReservedUserDataDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Controller",
        "LOG",
        "ScreenShots"
    };

    private static readonly HashSet<string> AllowedSetupExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".svm",
        ".ini",
        ".gal",
        ".txt",
        ".cfg",
        ".dat"
    };

    private static readonly string[] SensitivePasswordKeys =
    [
        "RaceCast Password",
        "Admin Password",
        "SuperAdminPassword",
        "Join Password",
        "Lobby Password",
        "Password"
    ];

    /// <summary>
    /// Creates a complete, immediately playable rFactor 1 driver profile under
    /// <c>UserData\&lt;driverName&gt;\</c> containing <c>&lt;driverName&gt;.plr</c>,
    /// <c>Controller.ini</c>, and <c>Multiplayer.ini</c>.
    /// </summary>
    public DriverProfileResult CreateProfile(
        string gameDir,
        string driverName,
        DriverProfilePreset preset,
        bool overwrite = false,
        string? gameDescription = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        if (!Enum.IsDefined(preset))
        {
            throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported driver profile preset.");
        }

        var normalizedName = ValidateDriverName(driverName);
        var effectiveGameDescription = NormalizeGameDescription(gameDescription);

        var profileDir = ResolveContainedProfileDirectory(gameDir, normalizedName);
        var plrPath = Path.Combine(profileDir, $"{normalizedName}.plr");
        var controllerPath = Path.Combine(profileDir, "Controller.ini");
        var multiplayerPath = Path.Combine(profileDir, "Multiplayer.ini");

        var alreadyExisted = ProfileAlreadyExists(profileDir, plrPath);
        if (alreadyExisted && !overwrite)
        {
            throw new InvalidOperationException(
                $"Driver profile '{normalizedName}' already exists at '{profileDir}'. Pass overwrite=true to replace it.");
        }

        // Build <driverName>.plr from bundled sanitized Alperen KISI baseline
        var plrLines = ProfileIniCodec.SplitTemplateLines(DriverProfileTemplates.BasePlrTemplate);
        var driverUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["RaceCast Email"] = string.Empty,
            ["RaceCast Password"] = string.Empty,
            ["Game Description"] = effectiveGameDescription,
            ["Save Game Description"] = effectiveGameDescription,
            ["Unique ID"] = GenerateUniqueId(normalizedName)
        };
        ProfileIniCodec.UpdateKeysInSection(plrLines, "[ DRIVER ]", driverUpdates, quoteValues: true, insertMissing: true);

        var graphicOverrides = DriverProfilePresets.GetGraphicOptionOverrides(preset);
        if (graphicOverrides.Count > 0)
        {
            ProfileIniCodec.UpdateKeysInSection(plrLines, "[ Graphic Options ]", graphicOverrides, quoteValues: true, insertMissing: true);
        }

        var soundOverrides = DriverProfilePresets.GetSoundOptionOverrides(preset);
        if (soundOverrides.Count > 0)
        {
            ProfileIniCodec.UpdateKeysInSection(plrLines, "[ Sound Options ]", soundOverrides, quoteValues: true, insertMissing: true);
        }

        // Build Controller.ini from bundled baseline
        var controllerLines = ProfileIniCodec.SplitTemplateLines(DriverProfileTemplates.BaseControllerIniTemplate);

        // Build Multiplayer.ini from bundled sanitized baseline, personalized to driverName
        var multiplayerLines = BuildSanitizedMultiplayerLines(normalizedName);

        Directory.CreateDirectory(profileDir);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(plrPath, plrLines);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(controllerPath, controllerLines);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(multiplayerPath, multiplayerLines);

        var writtenFiles = new List<string> { plrPath, controllerPath, multiplayerPath };
        var configRecommendation = DriverProfilePresets.GetInfo(preset).ConfigRecommendation;

        return new DriverProfileResult(
            ProfileName: normalizedName,
            ProfileDirectory: profileDir,
            PlrFilePath: plrPath,
            ControllerIniPath: controllerPath,
            MultiplayerIniPath: multiplayerPath,
            Preset: preset,
            WasImported: false,
            OverwroteExisting: alreadyExisted,
            WrittenFiles: writtenFiles,
            Warnings: Array.Empty<string>(),
            ConfigRecommendation: configRecommendation);
    }

    /// <summary>
    /// Imports an existing rFactor 1 driver profile from either a standalone <c>.plr</c> file
    /// or a profile directory (containing <c>&lt;name&gt;.plr</c> and optional <c>Controller.ini</c>,
    /// <c>Multiplayer.ini</c>, <c>*.cch</c>, <c>FavoriteAndFixedSetups.gal</c>, <c>Dedicated*.ini</c>,
    /// and <c>Settings\</c> setups).
    /// </summary>
    public DriverProfileResult ImportExistingProfile(
        string gameDir,
        string sourcePath,
        string? targetProfileName = null,
        bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        var fullSourcePath = Path.GetFullPath(sourcePath);
        var isFileSource = File.Exists(fullSourcePath);
        var isDirectorySource = !isFileSource && Directory.Exists(fullSourcePath);

        if (!isFileSource && !isDirectorySource)
        {
            throw new FileNotFoundException($"Source profile path was not found: '{sourcePath}'.", fullSourcePath);
        }

        string sourcePlrPath;
        string? sourceDirectory = null;

        if (isFileSource)
        {
            if (!string.Equals(Path.GetExtension(fullSourcePath), ".plr", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Selected file '{Path.GetFileName(fullSourcePath)}' is not a .plr driver profile file.");
            }

            sourcePlrPath = fullSourcePath;
        }
        else
        {
            sourceDirectory = fullSourcePath;
            sourcePlrPath = ResolveSourcePlrInDirectory(sourceDirectory);
        }

        var validation = ValidatePlrFile(sourcePlrPath);
        if (!validation.IsValid)
        {
            throw new InvalidDataException(
                validation.ErrorMessage ?? $"File '{Path.GetFileName(sourcePlrPath)}' is not a valid rFactor .plr profile.");
        }

        var sourceProfileName = Path.GetFileNameWithoutExtension(sourcePlrPath);
        var resolvedProfileName = targetProfileName is not null
            ? ValidateDriverName(targetProfileName)
            : ValidateDriverName(sourceProfileName);

        var targetDir = ResolveContainedProfileDirectory(gameDir, resolvedProfileName);
        var targetPlrPath = Path.Combine(targetDir, $"{resolvedProfileName}.plr");
        var targetControllerPath = Path.Combine(targetDir, "Controller.ini");
        var targetMultiplayerPath = Path.Combine(targetDir, "Multiplayer.ini");

        var alreadyExisted = ProfileAlreadyExists(targetDir, targetPlrPath);
        if (alreadyExisted && !overwrite)
        {
            throw new InvalidOperationException(
                $"Driver profile '{resolvedProfileName}' already exists at '{targetDir}'. Pass overwrite=true to replace it.");
        }

        var isRenamed = !string.Equals(sourceProfileName, resolvedProfileName, StringComparison.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var writtenFiles = new List<string>();

        // Read source PLR into memory before writing anything (safe even on in-place overwrite)
        var plrLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(sourcePlrPath).ToList();

        // Sanitize password keys if present in imported PLR
        var clearPasswords = BuildEmptyDictionary(SensitivePasswordKeys);
        ProfileIniCodec.UpdateExistingKeysAnywhere(plrLines, clearPasswords, quoteValues: true);

        if (isRenamed || targetProfileName is not null)
        {
            var renameUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Name"] = resolvedProfileName,
                ["Nickname"] = resolvedProfileName
            };
            ProfileIniCodec.UpdateExistingKeysAnywhere(plrLines, renameUpdates, quoteValues: true);
        }

        if (isRenamed)
        {
            var existingUniqueId = ReadSingleKeyValue(plrLines, "Unique ID");
            if (string.IsNullOrWhiteSpace(existingUniqueId)
                || string.Equals(existingUniqueId, "0", StringComparison.Ordinal)
                || string.Equals(existingUniqueId, ReferenceProfileUniqueId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                ProfileIniCodec.UpdateKeysInSection(
                    plrLines,
                    "[ DRIVER ]",
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Unique ID"] = GenerateUniqueId(resolvedProfileName)
                    },
                    quoteValues: true,
                    insertMissing: false);
            }
        }

        // Read optional Controller.ini and Multiplayer.ini from source directory before writing
        List<string>? importedControllerLines = null;
        List<string>? importedMultiplayerLines = null;

        if (sourceDirectory is not null)
        {
            var srcController = Path.Combine(sourceDirectory, "Controller.ini");
            if (File.Exists(srcController) && !IsReparsePoint(srcController))
            {
                importedControllerLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(srcController).ToList();
            }

            var srcMultiplayer = Path.Combine(sourceDirectory, "Multiplayer.ini");
            if (File.Exists(srcMultiplayer) && !IsReparsePoint(srcMultiplayer))
            {
                importedMultiplayerLines = ProfileIniCodec.ReadAllLinesLegacyAnsi(srcMultiplayer).ToList();
                ProfileIniCodec.UpdateExistingKeysAnywhere(importedMultiplayerLines, clearPasswords, quoteValues: true);

                if (isRenamed)
                {
                    var currentNick = ReadSingleKeyValue(importedMultiplayerLines, "Lobby Chat Nickname");
                    if (string.Equals(currentNick, sourceProfileName, StringComparison.OrdinalIgnoreCase))
                    {
                        ProfileIniCodec.UpdateKeysInSection(
                            importedMultiplayerLines,
                            "[ Multiplayer General Options ]",
                            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["Lobby Chat Nickname"] = resolvedProfileName
                            },
                            quoteValues: true,
                            insertMissing: false);
                    }

                    var currentGameName = ReadSingleKeyValue(importedMultiplayerLines, "Default Game Name");
                    if (string.Equals(currentGameName, sourceProfileName, StringComparison.OrdinalIgnoreCase))
                    {
                        ProfileIniCodec.UpdateKeysInSection(
                            importedMultiplayerLines,
                            "[ Multiplayer Server Options ]",
                            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["Default Game Name"] = resolvedProfileName
                            },
                            quoteValues: true,
                            insertMissing: false);
                    }
                }
            }
        }

        Directory.CreateDirectory(targetDir);

        // Write <resolvedProfileName>.plr
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(targetPlrPath, plrLines);
        writtenFiles.Add(targetPlrPath);

        // Write Controller.ini (imported or default fallback so profile is immediately playable)
        if (importedControllerLines is not null)
        {
            ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(targetControllerPath, importedControllerLines);
            writtenFiles.Add(targetControllerPath);
        }
        else if (!File.Exists(targetControllerPath))
        {
            var defaultControllerLines = ProfileIniCodec.SplitTemplateLines(DriverProfileTemplates.BaseControllerIniTemplate);
            ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(targetControllerPath, defaultControllerLines);
            writtenFiles.Add(targetControllerPath);
            warnings.Add("Controller.ini kaynakta bulunamadı; varsayılan Controller.ini oluşturuldu.");
        }

        // Write Multiplayer.ini (imported or sanitized default fallback)
        if (importedMultiplayerLines is not null)
        {
            ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(targetMultiplayerPath, importedMultiplayerLines);
            writtenFiles.Add(targetMultiplayerPath);
        }
        else if (!File.Exists(targetMultiplayerPath))
        {
            var defaultMpLines = BuildSanitizedMultiplayerLines(resolvedProfileName);
            ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(targetMultiplayerPath, defaultMpLines);
            writtenFiles.Add(targetMultiplayerPath);
            warnings.Add("Multiplayer.ini kaynakta bulunamadı; varsayılan Multiplayer.ini oluşturuldu.");
        }

        // Copy optional companion files and Settings\ setups when importing a directory
        if (sourceDirectory is not null
            && !string.Equals(
                sourceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                targetDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            CopyOptionalCompanionFiles(sourceDirectory, targetDir, writtenFiles, warnings);
        }

        return new DriverProfileResult(
            ProfileName: resolvedProfileName,
            ProfileDirectory: targetDir,
            PlrFilePath: targetPlrPath,
            ControllerIniPath: targetControllerPath,
            MultiplayerIniPath: targetMultiplayerPath,
            Preset: null,
            WasImported: true,
            OverwroteExisting: alreadyExisted,
            WrittenFiles: writtenFiles,
            Warnings: warnings,
            ConfigRecommendation: null);
    }

    /// <summary>
    /// Lists existing profiles under <c>UserData\</c> that have a matching <c>&lt;Name&gt;.plr</c>,
    /// distinguishing valid full profiles from corrupt or stub <c>.plr</c> files.
    /// </summary>
    public IReadOnlyList<DriverProfileSummary> ListProfiles(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var userDataDir = Path.Combine(Path.GetFullPath(gameDir), "UserData");
        if (!Directory.Exists(userDataDir))
        {
            return Array.Empty<DriverProfileSummary>();
        }

        var summaries = new List<DriverProfileSummary>();
        foreach (var dir in Directory.EnumerateDirectories(userDataDir))
        {
            var profileName = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(profileName) || ReservedUserDataDirectories.Contains(profileName))
            {
                continue;
            }

            var plrPath = Path.Combine(dir, $"{profileName}.plr");
            if (!File.Exists(plrPath))
            {
                continue;
            }

            var fileInfo = new FileInfo(plrPath);
            var validation = ValidatePlrFile(plrPath);
            string? gameDescription = null;

            if (validation.IsValid)
            {
                var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(plrPath);
                gameDescription = ReadSingleKeyValue(lines, "Game Description");
            }

            var settingsDir = Path.Combine(dir, "Settings");
            var hasSetups = Directory.Exists(settingsDir)
                && Directory.EnumerateFiles(settingsDir, "*", SearchOption.AllDirectories).Any();

            summaries.Add(new DriverProfileSummary(
                ProfileName: profileName,
                ProfileDirectory: dir,
                PlrFilePath: plrPath,
                IsValid: validation.IsValid,
                IsStub: validation.IsStub,
                HasControllerIni: File.Exists(Path.Combine(dir, "Controller.ini")),
                HasMultiplayerIni: File.Exists(Path.Combine(dir, "Multiplayer.ini")),
                HasSetups: hasSetups,
                GameDescription: gameDescription,
                ValidationIssue: validation.ErrorMessage,
                FileSizeBytes: fileInfo.Length,
                LastModifiedUtc: new DateTimeOffset(fileInfo.LastWriteTimeUtc, TimeSpan.Zero)));
        }

        summaries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.ProfileName, b.ProfileName));
        return summaries;
    }

    /// <summary>
    /// Returns localized descriptions (Turkish + English) for all 6 supported presets.
    /// </summary>
    public IReadOnlyList<DriverProfilePresetInfo> GetPresetDescriptions() =>
        DriverProfilePresets.GetAllDescriptions();

    /// <summary>
    /// Returns metadata for a single preset.
    /// </summary>
    public DriverProfilePresetInfo GetPresetInfo(DriverProfilePreset preset) =>
        DriverProfilePresets.GetInfo(preset);

    /// <summary>
    /// Returns the recommended <c>Config.ini</c> hardware-level settings for a preset.
    /// </summary>
    public ConfigIniRecommendation GetConfigIniRecommendation(DriverProfilePreset preset) =>
        DriverProfilePresets.GetInfo(preset).ConfigRecommendation;

    /// <summary>
    /// Applies the preset's recommended hardware-level graphics values (<c>ShaderLevel</c>,
    /// <c>ObjDetail</c>, <c>TexDetail</c>, <c>FSAA</c>) to root <c>Config.ini</c> under <c>[COMPONENTS]</c>.
    /// </summary>
    public void ApplyConfigIniRecommendation(string gameDir, DriverProfilePreset preset)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var rec = GetConfigIniRecommendation(preset);
        var configPath = Path.Combine(Path.GetFullPath(gameDir), "Config.ini");

        var lines = File.Exists(configPath)
            ? ProfileIniCodec.ReadAllLinesLegacyAnsi(configPath).ToList()
            : new List<string>();

        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ShaderLevel"] = rec.ShaderLevel.ToString(CultureInfo.InvariantCulture),
            ["ObjDetail"] = rec.ObjDetail.ToString(CultureInfo.InvariantCulture),
            ["TexDetail"] = rec.TexDetail.ToString(CultureInfo.InvariantCulture),
            ["FSAA"] = rec.Fsaa.ToString(CultureInfo.InvariantCulture)
        };

        ProfileIniCodec.UpdateKeysInSection(lines, "[COMPONENTS]", updates, quoteValues: false, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(configPath, lines);
    }

    /// <summary>
    /// Validates whether a <c>.plr</c> file is a genuine rFactor 1 profile (containing <c>[ DRIVER ]</c>
    /// or <c>[ Graphic Options ]</c> and a realistic number of key-value settings) rather than a corrupt
    /// binary file or a minimal stub.
    /// </summary>
    public DriverProfileValidationResult ValidatePlrFile(string plrFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plrFilePath);

        if (!File.Exists(plrFilePath))
        {
            return new DriverProfileValidationResult(
                IsValid: false,
                IsStub: false,
                KeyValueCount: 0,
                Sections: Array.Empty<string>(),
                ErrorMessage: $"Profile file does not exist: '{plrFilePath}'.");
        }

        var bytes = File.ReadAllBytes(plrFilePath);
        if (bytes.Length == 0)
        {
            return new DriverProfileValidationResult(
                IsValid: false,
                IsStub: false,
                KeyValueCount: 0,
                Sections: Array.Empty<string>(),
                ErrorMessage: "Profile .plr file is empty.");
        }

        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return new DriverProfileValidationResult(
                IsValid: false,
                IsStub: false,
                KeyValueCount: 0,
                Sections: Array.Empty<string>(),
                ErrorMessage: "Profile .plr file appears to be binary or corrupted (contains NUL bytes).");
        }

        var lines = ProfileIniCodec.DecodeLines(bytes);
        var sections = new List<string>();
        var sectionSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keyValueCount = 0;

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(';'))
            {
                continue;
            }

            if (ProfileIniCodec.IsSectionHeader(trimmed))
            {
                var sectionName = ProfileIniCodec.NormalizeSectionName(trimmed);
                if (sectionName.Length > 0 && sectionSet.Add(sectionName))
                {
                    sections.Add(sectionName);
                }

                continue;
            }

            if (ProfileIniCodec.TryReadKeyValue(trimmed, out _, out _))
            {
                keyValueCount++;
            }
        }

        var hasCoreSection = sectionSet.Contains("DRIVER") || sectionSet.Contains("Graphic Options");

        if (!hasCoreSection)
        {
            var looksLikeStub = keyValueCount > 0;
            return new DriverProfileValidationResult(
                IsValid: false,
                IsStub: looksLikeStub,
                KeyValueCount: keyValueCount,
                Sections: sections,
                ErrorMessage: looksLikeStub
                    ? "Stub .plr file: missing required [ DRIVER ] or [ Graphic Options ] sections."
                    : "Not a valid rFactor .plr file: no recognized sections or settings found.");
        }

        if (keyValueCount < MinimumValidPlrKeyValues)
        {
            return new DriverProfileValidationResult(
                IsValid: false,
                IsStub: true,
                KeyValueCount: keyValueCount,
                Sections: sections,
                ErrorMessage: $"Stub .plr file: only {keyValueCount} settings found (minimum {MinimumValidPlrKeyValues} required).");
        }

        return new DriverProfileValidationResult(
            IsValid: true,
            IsStub: false,
            KeyValueCount: keyValueCount,
            Sections: sections,
            ErrorMessage: null);
    }

    /// <summary>
    /// Validates and trims a driver profile name, rejecting empty names, path traversal,
    /// invalid Windows filename characters, Windows reserved device names, and reserved
    /// <c>UserData</c> directory names.
    /// </summary>
    public static string ValidateDriverName(string driverName)
    {
        if (!TryValidateDriverName(driverName, out var normalizedName, out var errorMessage))
        {
            throw new ArgumentException(errorMessage, nameof(driverName));
        }

        return normalizedName;
    }

    /// <summary>
    /// Non-throwing validation helper suitable for live UI input validation.
    /// </summary>
    public static bool TryValidateDriverName(
        string? driverName,
        out string normalizedName,
        out string? errorMessage)
    {
        normalizedName = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(driverName))
        {
            errorMessage = "Driver name cannot be empty or whitespace.";
            return false;
        }

        var trimmed = driverName.Trim();
        if (trimmed.Length == 0)
        {
            errorMessage = "Driver name cannot be empty.";
            return false;
        }

        if (trimmed.Length > MaxDriverNameLength)
        {
            errorMessage = $"Driver name cannot exceed {MaxDriverNameLength} characters.";
            return false;
        }

        if (trimmed.EndsWith('.'))
        {
            errorMessage = "Driver name cannot end with a period ('.').";
            return false;
        }

        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('/')
            || trimmed.Contains('\\')
            || trimmed.Contains(':')
            || trimmed.Contains('"')
            || trimmed.Contains('*')
            || trimmed.Contains('?')
            || trimmed.Contains('<')
            || trimmed.Contains('>')
            || trimmed.Contains('|')
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || trimmed.Any(char.IsControl)
            || !string.Equals(Path.GetFileName(trimmed), trimmed, StringComparison.Ordinal))
        {
            errorMessage = $"Invalid driver name '{driverName}': path traversal or disallowed filename characters detected.";
            return false;
        }

        var baseName = trimmed.Split('.')[0];
        if (WindowsReservedDeviceNames.Contains(baseName))
        {
            errorMessage = $"Driver name '{trimmed}' is a reserved Windows device name.";
            return false;
        }

        if (ReservedUserDataDirectories.Contains(trimmed))
        {
            errorMessage = $"Driver name '{trimmed}' conflicts with a reserved rFactor UserData directory.";
            return false;
        }

        normalizedName = trimmed;
        return true;
    }

    private static List<string> BuildSanitizedMultiplayerLines(string driverName)
    {
        var lines = ProfileIniCodec.SplitTemplateLines(DriverProfileTemplates.BaseMultiplayerIniTemplate);

        ProfileIniCodec.UpdateKeysInSection(
            lines,
            "[ Multiplayer General Options ]",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Default IP Address"] = string.Empty,
                ["Lobby Chat Nickname"] = driverName
            },
            quoteValues: true,
            insertMissing: true);

        ProfileIniCodec.UpdateKeysInSection(
            lines,
            "[ Multiplayer Server Options ]",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Default Game Name"] = driverName,
                ["SuperAdminPassword"] = string.Empty,
                ["Admin Password"] = string.Empty,
                ["Join Password"] = string.Empty,
                ["MOTD"] = string.Empty
            },
            quoteValues: true,
            insertMissing: true);

        return lines;
    }

    private static string ResolveSourcePlrInDirectory(string sourceDirectory)
    {
        var plrFiles = Directory.EnumerateFiles(sourceDirectory, "*.plr", SearchOption.TopDirectoryOnly)
            .Where(f => !IsReparsePoint(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (plrFiles.Count == 0)
        {
            throw new InvalidDataException($"No .plr profile file found in directory '{sourceDirectory}'.");
        }

        var folderName = Path.GetFileName(sourceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var matchingByFolder = plrFiles.FirstOrDefault(
            f => string.Equals(Path.GetFileNameWithoutExtension(f), folderName, StringComparison.OrdinalIgnoreCase));

        if (matchingByFolder is not null)
        {
            return matchingByFolder;
        }

        if (plrFiles.Count == 1)
        {
            return plrFiles[0];
        }

        throw new InvalidDataException(
            $"Multiple .plr files found in '{sourceDirectory}' and none matches the folder name '{folderName}'. Select a specific .plr file instead.");
    }

    private static void CopyOptionalCompanionFiles(
        string sourceDirectory,
        string targetDirectory,
        List<string> writtenFiles,
        List<string> warnings)
    {
        var targetWithSep = EnsureTrailingSeparator(Path.GetFullPath(targetDirectory));

        foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(file);
            if (IsReparsePoint(file))
            {
                warnings.Add($"Atlandı (sembolik bağlantı): {fileName}");
                continue;
            }

            var isCch = string.Equals(Path.GetExtension(fileName), ".cch", StringComparison.OrdinalIgnoreCase);
            var isFixedSetups = string.Equals(fileName, "FavoriteAndFixedSetups.gal", StringComparison.OrdinalIgnoreCase);
            var isDedicatedIni = fileName.StartsWith("Dedicated", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetExtension(fileName), ".ini", StringComparison.OrdinalIgnoreCase);

            if (!isCch && !isFixedSetups && !isDedicatedIni)
            {
                continue;
            }

            var destPath = Path.GetFullPath(Path.Combine(targetDirectory, fileName));
            if (!destPath.StartsWith(targetWithSep, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Güvenlik nedeniyle atlandı: {fileName}");
                continue;
            }

            File.Copy(file, destPath, overwrite: true);
            writtenFiles.Add(destPath);
        }

        var sourceSettingsDir = Path.Combine(sourceDirectory, "Settings");
        if (Directory.Exists(sourceSettingsDir) && !IsReparsePoint(sourceSettingsDir))
        {
            var targetSettingsDir = Path.Combine(targetDirectory, "Settings");
            CopySettingsRecursive(sourceSettingsDir, targetSettingsDir, targetWithSep, writtenFiles, warnings);
        }
    }

    private static void CopySettingsRecursive(
        string sourceDir,
        string targetDir,
        string profileRootWithSep,
        List<string> writtenFiles,
        List<string> warnings)
    {
        var fullTargetDir = Path.GetFullPath(targetDir);
        if (!fullTargetDir.StartsWith(profileRootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Güvenlik nedeniyle ayar klasörü atlandı: {sourceDir}");
            return;
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(file);
            if (IsReparsePoint(file))
            {
                warnings.Add($"Atlandı (sembolik bağlantı): Settings\\{fileName}");
                continue;
            }

            var ext = Path.GetExtension(fileName);
            if (!AllowedSetupExtensions.Contains(ext))
            {
                continue;
            }

            var destFile = Path.GetFullPath(Path.Combine(fullTargetDir, fileName));
            if (!destFile.StartsWith(profileRootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Güvenlik nedeniyle setup dosyası atlandı: {fileName}");
                continue;
            }

            Directory.CreateDirectory(fullTargetDir);
            File.Copy(file, destFile, overwrite: true);
            writtenFiles.Add(destFile);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var subName = Path.GetFileName(subDir);
            if (IsReparsePoint(subDir) || string.IsNullOrWhiteSpace(subName) || subName.Contains("..", StringComparison.Ordinal))
            {
                warnings.Add($"Atlandı (güvensiz alt klasör): Settings\\{subName}");
                continue;
            }

            CopySettingsRecursive(subDir, Path.Combine(fullTargetDir, subName), profileRootWithSep, writtenFiles, warnings);
        }
    }

    private static string ResolveContainedProfileDirectory(string gameDir, string profileName)
    {
        var userDataDir = Path.GetFullPath(Path.Combine(Path.GetFullPath(gameDir), "UserData"));
        var userDataWithSep = EnsureTrailingSeparator(userDataDir);
        var profileDir = Path.GetFullPath(Path.Combine(userDataDir, profileName));

        if (!profileDir.StartsWith(userDataWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Driver profile '{profileName}' escapes UserData directory.", nameof(profileName));
        }

        return profileDir;
    }

    private static string NormalizeGameDescription(string? gameDescription)
    {
        if (string.IsNullOrWhiteSpace(gameDescription))
        {
            return DriverProfileTemplates.DefaultGameDescription;
        }

        var trimmed = gameDescription.Trim();
        if (trimmed.Contains('/')
            || trimmed.Contains('\\')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains(':')
            || trimmed.Contains('"')
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(Path.GetFileName(trimmed), trimmed, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid game description '{gameDescription}'.", nameof(gameDescription));
        }

        if (!trimmed.EndsWith(".rfm", StringComparison.OrdinalIgnoreCase))
        {
            trimmed += ".rfm";
        }

        return trimmed;
    }

    private static bool ProfileAlreadyExists(string profileDir, string plrPath) =>
        File.Exists(plrPath)
        || (Directory.Exists(profileDir) && Directory.EnumerateFileSystemEntries(profileDir).Any());

    private static string GenerateUniqueId(string driverName)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(driverName.ToUpperInvariant()));
        int raw = BinaryPrimitives.ReadInt16LittleEndian(hash.AsSpan(0, 2));
        if (raw == 0 || raw == ReferenceProfileUniqueId)
        {
            raw = -13826;
        }

        return raw.ToString(CultureInfo.InvariantCulture);
    }

    private static string? ReadSingleKeyValue(IEnumerable<string> lines, string targetKey)
    {
        foreach (var line in lines)
        {
            if (ProfileIniCodec.TryReadKeyValue(line, out var key, out var value)
                && string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    private static Dictionary<string, string> BuildEmptyDictionary(IEnumerable<string> keys)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            dict[key] = string.Empty;
        }

        return dict;
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static string EnsureTrailingSeparator(string dir) =>
        dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
}
