using System.IO;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Hud;

namespace Rf1Launcher.UI.Services;

public sealed class LauncherSettings
{
    public const int CurrentSchemaVersion = 2;

    // Defaults to 0 so legacy pre-v4.1.1 settings.json files without this property trigger one-time migration.
    public int SettingsSchemaVersion { get; set; }
    public string GameDir { get; set; } = string.Empty;
    public string VaultDir { get; set; } = string.Empty;
    public string DriverProfile { get; set; } = "Player";
    public bool UseFullProc { get; set; } = true;
    public bool UseHighPrio { get; set; }
    public bool TerminateOnRuntimeViolation { get; set; }
    public bool EnableSuspiciousProcessScan { get; set; } = true;
    public string CompanionUrl { get; set; } = "http://127.0.0.1:5099";
    public bool UseCompanionAntiBypass { get; set; } = true;
    public string LastQuickConnect { get; set; } = "127.0.0.1:34297";
    public string? LastAdminKeyPath { get; set; }
    public string UiLanguage { get; set; } = "tr";
    public bool UseTurkishGameTranslation { get; set; } = true;
    public bool EnableInGameHud { get; set; } = false;
    public string HudDirectory { get; set; } = string.Empty;
    public bool IsAdminMode { get; set; } = false;
    public List<string> QuickConnectHistory { get; set; } = new();
}

public static class LauncherSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Lazy<string> _appDataDirectory = new(ResolveAppDataDirectory);

    public static string AppDataDirectory => _appDataDirectory.Value;

    public static string SettingsFilePath => Path.Combine(AppDataDirectory, "settings.json");
    public static string FavoritesFilePath => Path.Combine(AppDataDirectory, "favorites.json");
    public static string AuditLogsDirectory => Path.Combine(AppDataDirectory, "AuditLogs");
    public static string CompanionLogsDirectory => Path.Combine(AppDataDirectory, "CompanionLogs");
    public static string StateDirectory => Path.Combine(AppDataDirectory, "state");

    private static string ResolveAppDataDirectory()
    {
        var portableDir = Path.Combine(AppContext.BaseDirectory, "LauncherData");
        try
        {
            Directory.CreateDirectory(portableDir);
            var probeFile = Path.Combine(portableDir, $".write_probe_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probeFile, "ok");
            File.Delete(probeFile);
            return portableDir;
        }
        catch
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rf1Launcher");
        }
    }

    public static LauncherSettings LoadOrCreateDefault()
    {
        LauncherSettings? loaded = null;
        if (File.Exists(SettingsFilePath))
        {
            try
            {
                var json = File.ReadAllText(SettingsFilePath);
                loaded = JsonSerializer.Deserialize<LauncherSettings>(json, JsonOptions);
            }
            catch
            {
                loaded = null;
            }
        }

        var settings = loaded ?? new LauncherSettings { SettingsSchemaVersion = LauncherSettings.CurrentSchemaVersion };
        // One-time v4.1.1 migration: pre-v4.1.1 settings.json files saved UseFullProc=false
        // (which causes rFactor.exe + DXVK to self-pin to Logical Core 0). Migrate once to true
        // while preserving any explicit user choice made in v4.1.1+.
        if (loaded is not null && settings.SettingsSchemaVersion < LauncherSettings.CurrentSchemaVersion)
        {
            settings.UseFullProc = true;
            settings.SettingsSchemaVersion = LauncherSettings.CurrentSchemaVersion;
            try
            {
                File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings, JsonOptions), new UTF8Encoding(false));
            }
            catch
            {
                // Non-fatal: migrated value is still active in memory.
            }
        }
        settings.UiLanguage = LocalizationService.NormalizeLanguage(settings.UiLanguage);

        var (defaultGameDir, defaultVaultDir, defaultHudDir) = DiscoverDefaultWorkspacePaths();

        // Auto-recover if the portable folder was moved/renamed on a friend's PC.
        if (string.IsNullOrWhiteSpace(settings.GameDir) ||
            (!Directory.Exists(settings.GameDir) && Directory.Exists(defaultGameDir)))
        {
            settings.GameDir = defaultGameDir;
        }

        if (string.IsNullOrWhiteSpace(settings.VaultDir) ||
            (!Directory.Exists(settings.VaultDir) && Directory.Exists(defaultVaultDir)))
        {
            settings.VaultDir = defaultVaultDir;
        }

        if (string.IsNullOrWhiteSpace(settings.HudDirectory) ||
            (!Directory.Exists(settings.HudDirectory) && Directory.Exists(defaultHudDir)))
        {
            if (Directory.Exists(settings.GameDir))
            {
                var discovered = HudOverlaySupervisor.DiscoverHud(settings.GameDir, defaultHudDir);
                settings.HudDirectory = discovered.HudDirectory ?? defaultHudDir;
            }
            else
            {
                settings.HudDirectory = defaultHudDir;
            }
        }

        return settings;
    }

    private static readonly SemaphoreSlim SaveLock = new(1, 1);

    public static async Task SaveAsync(LauncherSettings settings, CancellationToken ct = default)
    {
        await SaveLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(AppDataDirectory);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tempPath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), ct);
                File.Move(tempPath, SettingsFilePath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }
        finally
        {
            SaveLock.Release();
        }
    }

    public static (string GameDir, string VaultDir, string HudDir) DiscoverDefaultWorkspacePaths()
    {
        // Prioritize AppContext.BaseDirectory so portable releases always locate the game beside Rf1Launcher.exe
        // even when launched from a shortcut or different working directory.
        string[] seeds = [AppContext.BaseDirectory, Environment.CurrentDirectory];

        // Pass 1: Look for verified workspace containing rFactor.exe
        foreach (var seed in seeds)
        {
            var current = new DirectoryInfo(Path.GetFullPath(seed));
            for (var depth = 0; depth < 7 && current is not null; depth++)
            {
                // Candidate A: <dir>\rFChallenge99-02_v2\rFactor\rFactor.exe
                var candidateRoot = Path.Combine(current.FullName, "rFChallenge99-02_v2");
                var candidateGame = Path.Combine(candidateRoot, "rFactor");
                if (File.Exists(Path.Combine(candidateGame, "rFactor.exe")))
                {
                    return (
                        candidateGame,
                        Path.Combine(candidateRoot, "vault"),
                        Path.Combine(candidateRoot, "hud"));
                }

                // Candidate B: <dir>\rFactor\rFactor.exe
                var directGame = Path.Combine(current.FullName, "rFactor");
                if (File.Exists(Path.Combine(directGame, "rFactor.exe")))
                {
                    return (
                        directGame,
                        Path.Combine(current.FullName, "vault"),
                        Path.Combine(current.FullName, "hud"));
                }

                // Candidate C: <dir>\rFactor.exe directly
                if (File.Exists(Path.Combine(current.FullName, "rFactor.exe")))
                {
                    var parent = current.Parent?.FullName ?? current.FullName;
                    return (
                        current.FullName,
                        Path.Combine(parent, "vault"),
                        Path.Combine(parent, "hud"));
                }

                current = current.Parent;
            }
        }

        // Pass 2: Fallback to first existing rFChallenge99-02_v2 directory even without rFactor.exe
        foreach (var seed in seeds)
        {
            var current = new DirectoryInfo(Path.GetFullPath(seed));
            for (var depth = 0; depth < 7 && current is not null; depth++)
            {
                var candidateRoot = Path.Combine(current.FullName, "rFChallenge99-02_v2");
                if (Directory.Exists(candidateRoot))
                {
                    return (
                        Path.Combine(candidateRoot, "rFactor"),
                        Path.Combine(candidateRoot, "vault"),
                        Path.Combine(candidateRoot, "hud"));
                }

                current = current.Parent;
            }
        }

        var fallbackRoot = Path.Combine(Environment.CurrentDirectory, "rFChallenge99-02_v2");
        return (
            Path.Combine(fallbackRoot, "rFactor"),
            Path.Combine(fallbackRoot, "vault"),
            Path.Combine(fallbackRoot, "hud"));
    }
}
