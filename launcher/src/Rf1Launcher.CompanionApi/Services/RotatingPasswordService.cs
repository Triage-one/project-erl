using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Rf1Launcher.Core.Dedicated;

namespace Rf1Launcher.CompanionApi.Services;

/// <summary>
/// Periodically rotates the ephemeral server join password and syncs it to
/// <c>UserData\&lt;Profile&gt;\Multiplayer.ini</c> via <see cref="RfactorConfigManager"/>.
/// </summary>
public sealed class RotatingPasswordService : BackgroundService
{
    private const string PasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    private readonly IOptionsMonitor<CompanionOptions> _options;
    private readonly ILogger<RotatingPasswordService> _logger;
    private readonly RfactorConfigManager _configManager = new();
    private readonly object _lock = new();

    private string _currentPassword;
    private DateTimeOffset _lastRotatedUtc = DateTimeOffset.UtcNow;

    public RotatingPasswordService(
        IOptionsMonitor<CompanionOptions> options,
        ILogger<RotatingPasswordService> logger)
    {
        _options = options;
        _logger = logger;
        _currentPassword = GeneratePassword();
    }

    public string CurrentPassword
    {
        get
        {
            lock (_lock)
            {
                return _currentPassword;
            }
        }
    }

    public DateTimeOffset LastRotatedUtc
    {
        get
        {
            lock (_lock)
            {
                return _lastRotatedUtc;
            }
        }
    }

    /// <summary>
    /// Generates a new join password and writes it to <c>Multiplayer.ini</c> when
    /// <see cref="CompanionOptions.GameDir"/> and <see cref="CompanionOptions.ServerProfile"/> are configured.
    /// </summary>
    public string RotateNow()
    {
        var next = GeneratePassword();
        lock (_lock)
        {
            _currentPassword = next;
            _lastRotatedUtc = DateTimeOffset.UtcNow;
        }

        SyncToMultiplayerIni(next);
        return next;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        SyncToMultiplayerIni(CurrentPassword);

        while (!stoppingToken.IsCancellationRequested)
        {
            var minutes = _options.CurrentValue.RotatePasswordMinutes;
            if (minutes <= 0)
            {
                _logger.LogInformation(
                    "Automatic periodic password rotation is disabled (RotatePasswordMinutes={Minutes}). Initial password synced on startup only.",
                    minutes);
                break;
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            RotateNow();
        }
    }

    private void SyncToMultiplayerIni(string password)
    {
        var opts = _options.CurrentValue;
        if (string.IsNullOrWhiteSpace(opts.GameDir) || string.IsNullOrWhiteSpace(opts.ServerProfile))
        {
            return;
        }

        try
        {
            _configManager.UpdateMultiplayerIni(opts.GameDir, opts.ServerProfile, joinPassword: password);
            _logger.LogInformation(
                "Synced rotating join password to Multiplayer.ini for profile '{Profile}'.",
                opts.ServerProfile);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to sync rotating join password to Multiplayer.ini for profile '{Profile}'.",
                opts.ServerProfile);
        }
    }

    /// <summary>
    /// rFactor 1 safe default length for auto-generated join passwords (10 chars).
    /// Overly long join passwords can cause rFactor 1 clients to stop responding on connect.
    /// </summary>
    public const int DefaultRfactorSafePasswordLength = 10;

    private static string GeneratePassword(int length = DefaultRfactorSafePasswordLength)
    {
        Span<char> buffer = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            buffer[i] = PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)];
        }

        return new string(buffer);
    }
}
