using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rf1Launcher.Core.Networking;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class MultiplayerViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;

    [ObservableProperty]
    private string _serverHost = "127.0.0.1";

    [ObservableProperty]
    private int _serverPort = 34297;

    [ObservableProperty]
    private string _serverName = string.Empty;

    [ObservableProperty]
    private string _joinPassword = string.Empty;

    [ObservableProperty]
    private bool _useCompanionAntiBypass;

    [ObservableProperty]
    private string _companionUrl;

    [ObservableProperty]
    private string _probeResultText = string.Empty;

    [ObservableProperty]
    private bool _lastProbeOk;

    [ObservableProperty]
    private string _companionStatusText = string.Empty;

    [ObservableProperty]
    private FavoriteServer? _selectedFavorite;

    public ObservableCollection<FavoriteServer> Favorites { get; } = new();

    public MultiplayerViewModel(LauncherContext context)
    {
        _context = context;
        _useCompanionAntiBypass = context.Settings.UseCompanionAntiBypass;
        _companionUrl = context.Settings.CompanionUrl;
        _serverName = _loc["Mp_DefaultServerName"];
        _probeResultText = _loc["Mp_NotProbed"];
        _companionStatusText = _loc["Common_NotChecked"];

        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsBusy))
            {
                JoinServerCommand.NotifyCanExecuteChanged();
            }
        };

        _loc.LanguageChanged += (_, _) =>
        {
            if (string.Equals(ProbeResultText, "Not probed", StringComparison.Ordinal) ||
                string.Equals(ProbeResultText, "Test edilmedi", StringComparison.Ordinal))
            {
                ProbeResultText = _loc["Mp_NotProbed"];
            }

            if (string.Equals(CompanionStatusText, "Not checked", StringComparison.Ordinal) ||
                string.Equals(CompanionStatusText, "Henüz kontrol edilmedi", StringComparison.Ordinal))
            {
                CompanionStatusText = _loc["Common_NotChecked"];
            }

            if (string.Equals(ServerName, "League Dedicated Server", StringComparison.Ordinal) ||
                string.Equals(ServerName, "Lig Özel Sunucusu", StringComparison.Ordinal))
            {
                ServerName = _loc["Mp_DefaultServerName"];
            }
        };
    }

    public async Task LoadFavoritesAsync()
    {
        try
        {
            var items = await _context.FavoritesStore.LoadAsync(LauncherSettingsStore.FavoritesFilePath);
            Favorites.Clear();
            foreach (var item in items)
            {
                Favorites.Add(item);
            }
        }
        catch (Exception ex)
        {
            Favorites.Clear();
            _context.StatusMessage = _loc.Format("Mp_FavoritesLoadFailed", ex.Message);
        }
    }

    partial void OnSelectedFavoriteChanged(FavoriteServer? value)
    {
        if (value is null)
        {
            return;
        }

        ServerName = value.Name;
        ServerHost = value.Host;
        ServerPort = value.Port;
        UseCompanionAntiBypass = value.UseCompanion;
        CompanionUrl = value.CompanionUrl ?? string.Empty;
        JoinPassword = string.Empty;
    }

    private bool ValidateHostAndPort(out string trimmedHost, out int effectivePort, out string? error)
    {
        trimmedHost = (ServerHost ?? string.Empty).Trim();
        effectivePort = ServerPort;

        if (string.IsNullOrWhiteSpace(trimmedHost) ||
            trimmedHost.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '\0'))
        {
            error = _loc["Mp_EnterValidHost"];
            return false;
        }

        // If the user pasted "ip:port" into Host / IP, split and validate it so we never emit "ip:badport:port".
        var colonIdx = trimmedHost.LastIndexOf(':');
        if (colonIdx >= 0)
        {
            if (trimmedHost.IndexOf(':') != colonIdx)
            {
                error = _loc["Mp_EnterValidHost"];
                return false;
            }

            var hostPart = trimmedHost[..colonIdx];
            var portPart = trimmedHost[(colonIdx + 1)..];
            if (string.IsNullOrWhiteSpace(hostPart) ||
                !int.TryParse(portPart, out var parsedPort) ||
                parsedPort is < 1 or > 65535)
            {
                error = _loc["Mp_InvalidPort"];
                return false;
            }

            trimmedHost = hostPart;
            effectivePort = parsedPort;
            ServerHost = hostPart;
            ServerPort = parsedPort;
        }

        if (effectivePort is < 1 or > 65535)
        {
            error = _loc["Mp_InvalidPort"];
            return false;
        }

        error = null;
        return true;
    }

    [RelayCommand]
    private async Task ProbeServerAsync()
    {
        if (!ValidateHostAndPort(out var host, out var port, out var err))
        {
            ProbeResultText = err!;
            LastProbeOk = false;
            return;
        }

        try
        {
            ProbeResultText = _loc.Format("Mp_Probing", host, port);
            var res = await _context.ProbeService.ProbeRfactorServerAsync(host, port);
            LastProbeOk = res.TcpReachable;
            if (res.TcpReachable)
            {
                var respondedPort = res.RespondedPort ?? port;
                ProbeResultText = respondedPort != port
                    ? _loc.Format("Mp_OnlineSimPort", res.LatencyMs, respondedPort)
                    : _loc.Format("Mp_Online", res.LatencyMs, respondedPort);
            }
            else
            {
                ProbeResultText = _loc.Format("Mp_Unreachable", res.Error);
            }
        }
        catch (Exception ex)
        {
            LastProbeOk = false;
            ProbeResultText = _loc.Format("Mp_Unreachable", ex.Message);
        }
    }

    [RelayCommand]
    private async Task TestCompanionAsync()
    {
        if (string.IsNullOrWhiteSpace(CompanionUrl))
        {
            CompanionStatusText = _loc["Mp_EnterCompanionUrl"];
            return;
        }

        try
        {
            var status = await _context.CompanionClient.GetStatusAsync(CompanionUrl.Trim());
            CompanionStatusText = _loc.Format(
                "Mp_CompanionOnline",
                status.SessionState,
                status.ServerIpPort,
                status.ActiveDrivers);
        }
        catch (Exception ex)
        {
            CompanionStatusText = _loc.Format("Mp_ErrorPrefix", ex.Message);
        }
    }

    [RelayCommand]
    private async Task AddFavoriteAsync()
    {
        if (!ValidateHostAndPort(out var host, out var port, out var err))
        {
            _context.StatusMessage = err!;
            return;
        }

        try
        {
            var entry = new FavoriteServer(
                Name: string.IsNullOrWhiteSpace(ServerName) ? $"{host}:{port}" : ServerName.Trim(),
                Host: host,
                Port: port,
                CompanionUrl: string.IsNullOrWhiteSpace(CompanionUrl) ? null : CompanionUrl.Trim(),
                UseCompanion: UseCompanionAntiBypass);

            Favorites.Add(entry);
            await _context.FavoritesStore.SaveAsync(LauncherSettingsStore.FavoritesFilePath, Favorites);
            _context.StatusMessage = _loc.Format("Mp_SavedFavorite", entry.Name);
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Mp_FavoritesSaveFailed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task RemoveFavoriteAsync()
    {
        if (SelectedFavorite is null)
        {
            return;
        }

        try
        {
            var name = SelectedFavorite.Name;
            Favorites.Remove(SelectedFavorite);
            SelectedFavorite = null;
            await _context.FavoritesStore.SaveAsync(LauncherSettingsStore.FavoritesFilePath, Favorites);
            _context.StatusMessage = _loc.Format("Mp_RemovedFavorite", name);
        }
        catch (Exception ex)
        {
            _context.StatusMessage = _loc.Format("Mp_FavoritesSaveFailed", ex.Message);
        }
    }

    private bool CanJoinServer() => !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanJoinServer))]
    private async Task JoinServerAsync()
    {
        if (!ValidateHostAndPort(out var host, out var port, out var err))
        {
            _context.StatusMessage = err!;
            return;
        }

        _context.Settings.UseCompanionAntiBypass = UseCompanionAntiBypass;
        _context.Settings.CompanionUrl = (CompanionUrl ?? string.Empty).Trim();
        try
        {
            await _context.SaveSettingsAsync();
        }
        catch (Exception ex)
        {
            _context.StatusMessage = ex.Message;
        }

        var endpoint = $"{host}:{port}";
        var companion = UseCompanionAntiBypass
            ? (!string.IsNullOrWhiteSpace(CompanionUrl) ? CompanionUrl.Trim() : $"http://{host}:5099")
            : null;
        var pwd = string.IsNullOrWhiteSpace(JoinPassword) ? null : JoinPassword;

        // Clear password field immediately after passing to launch (triggers PasswordBox.Clear via view)
        JoinPassword = string.Empty;

        await _context.LaunchGameAsync(connectEndpoint: endpoint, companionUrl: companion, directPassword: pwd);
    }
}
