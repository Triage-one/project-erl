namespace Rf1Launcher.Core.Profiles;

/// <summary>
/// Rich result returned by <see cref="DriverProfileService.CreateProfile"/> and
/// <see cref="DriverProfileService.ImportExistingProfile"/>.
/// </summary>
public sealed record DriverProfileResult(
    string ProfileName,
    string ProfileDirectory,
    string PlrFilePath,
    string ControllerIniPath,
    string MultiplayerIniPath,
    DriverProfilePreset? Preset,
    bool WasImported,
    bool OverwroteExisting,
    IReadOnlyList<string> WrittenFiles,
    IReadOnlyList<string> Warnings,
    ConfigIniRecommendation? ConfigRecommendation = null);

/// <summary>
/// Summary of an existing profile folder under <c>UserData\</c>, distinguishing valid full
/// rFactor 1 profiles from corrupt or stub <c>.plr</c> files.
/// </summary>
public sealed record DriverProfileSummary(
    string ProfileName,
    string ProfileDirectory,
    string PlrFilePath,
    bool IsValid,
    bool IsStub,
    bool HasControllerIni,
    bool HasMultiplayerIni,
    bool HasSetups,
    string? GameDescription,
    string? ValidationIssue,
    long FileSizeBytes,
    DateTimeOffset LastModifiedUtc);

/// <summary>
/// Result of validating whether a <c>.plr</c> file is a real rFactor 1 player profile.
/// </summary>
public sealed record DriverProfileValidationResult(
    bool IsValid,
    bool IsStub,
    int KeyValueCount,
    IReadOnlyList<string> Sections,
    string? ErrorMessage);
