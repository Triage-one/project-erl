namespace Rf1Launcher.Core.Graphics;

/// <summary>
/// Supported in-place graphics quality presets (Low, Medium, High, Ultra).
/// All presets enforce DX8+ (<c>ShaderLevel >= 2</c>; 0=Auto, 1=DX7 forbidden, 2=DX8, 3=DX9), RFE Weather Plugin minimums,
/// and <c>Extra Stats="1"</c>.
/// </summary>
public enum GraphicsQualityPreset
{
    Low = 0,
    Medium = 1,
    High = 2,
    Ultra = 3
}

/// <summary>
/// Complete definition of an in-place graphics quality preset covering both root <c>Config.ini</c>
/// and active <c>.PLR</c> sections.
/// </summary>
public sealed record GraphicsQualityPresetDefinition(
    GraphicsQualityPreset Preset,
    string DisplayNameTr,
    string DisplayNameEn,
    string DescriptionTr,
    string DescriptionEn,
    int ShaderLevel,
    int ObjDetail,
    int TexDetail,
    int Fsaa,
    IReadOnlyDictionary<string, string> GraphicOptions,
    IReadOnlyDictionary<string, string> GameOptions,
    IReadOnlyDictionary<string, string> SoundOptions);

/// <summary>
/// Result of validating a <see cref="GraphicsQualityPresetDefinition"/> against DX8+ and RFE Weather Plugin rules.
/// </summary>
public sealed record GraphicsPresetValidationResult(
    bool IsCompliant,
    IReadOnlyList<string> Violations);

/// <summary>
/// Backup status for <c>Config.ini.bak</c> and <c>&lt;Player&gt;.PLR.bak</c>.
/// </summary>
public sealed record GraphicsBackupStatus(
    bool ConfigIniBackupExists,
    bool PlrBackupExists,
    string ConfigIniBackupPath,
    string PlrBackupPath)
{
    public bool AnyBackupExists => ConfigIniBackupExists || PlrBackupExists;
}

/// <summary>
/// Snapshot of the active profile's current graphics configuration and backup status.
/// </summary>
public sealed record CurrentGraphicsState(
    string ProfileName,
    string PlrPath,
    string ConfigIniPath,
    int? ShaderLevel,
    bool IsDx7,
    bool HasExtraStats,
    GraphicsBackupStatus BackupStatus);

/// <summary>
/// Result of applying an in-place graphics preset.
/// </summary>
public sealed record GraphicsApplyResult(
    GraphicsQualityPreset Preset,
    string ProfileName,
    string PlrPath,
    string ConfigIniPath,
    string PlrBackupPath,
    string ConfigIniBackupPath,
    bool CreatedPlrBackup,
    bool CreatedConfigIniBackup,
    int AppliedShaderLevel,
    int? PreviousShaderLevel,
    bool UpgradedFromDx7);

/// <summary>
/// Result of restoring original <c>.bak</c> files.
/// </summary>
public sealed record GraphicsRestoreResult(
    bool RestoredConfigIni,
    bool RestoredPlr,
    string ConfigIniPath,
    string PlrPath);
