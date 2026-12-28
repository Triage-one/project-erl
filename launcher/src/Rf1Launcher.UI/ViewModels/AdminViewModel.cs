using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Graphics;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Pe;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class AdminViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private readonly AdminAlertStore _companionAlertStore = new(LauncherSettingsStore.CompanionLogsDirectory);
    private readonly AdminAlertStore _auditAlertStore = new(LauncherSettingsStore.AuditLogsDirectory);
    private string _trackedGameDir;

    public ObservableCollection<AdminAlertRecord> AdminAlerts { get; } = new();

    [ObservableProperty]
    private AdminAlertRecord? _selectedAdminAlert;

    [ObservableProperty]
    private string _adminAlertsStatus = string.Empty;

    [ObservableProperty]
    private string _adminAlertsHeader = string.Empty;

    [ObservableProperty]
    private string _adminAlertsSubtitle = string.Empty;

    [ObservableProperty]
    private string _refreshAlertsLabel = string.Empty;

    [ObservableProperty]
    private string _clearAlertsLabel = string.Empty;

    [ObservableProperty]
    private string _copyNoticeLabel = string.Empty;

    [ObservableProperty]
    private string _copyManualKickLabel = string.Empty;

    [ObservableProperty]
    private string _generatedKeyId = "-";

    [ObservableProperty]
    private string _generatedPublicKeyBase64 = "-";

    [ObservableProperty]
    private string _keySaveStatus = string.Empty;

    [ObservableProperty]
    private string _signingKeyPath = string.Empty;

    [ObservableProperty]
    private string _modId = "F1_Challenge_1999_2002_v4";

    [ObservableProperty]
    private bool _allowLargeAddressAware;

    [ObservableProperty]
    private bool _includeVehicleMas = true;

    [ObservableProperty]
    private string _manifestBuildStatus = string.Empty;

    [ObservableProperty]
    private string _peTargetPath = string.Empty;

    [ObservableProperty]
    private string _peValidText = "-";

    [ObservableProperty]
    private string _peArchText = "-";

    [ObservableProperty]
    private string _peLaaText = "-";

    [ObservableProperty]
    private string _peSha256Text = "-";

    [ObservableProperty]
    private string _peFileSizeText = "-";

    public AdminViewModel(LauncherContext context)
    {
        _context = context;
        _trackedGameDir = context.Settings.GameDir;
        _signingKeyPath = context.Settings.LastAdminKeyPath ?? string.Empty;
        _peTargetPath = Path.Combine(context.Settings.GameDir, "rFactor.exe");
        _keySaveStatus = _loc["Adm_KeyOutsideRepoHint"];
        _manifestBuildStatus = _loc["Adm_SelectKeyHint"];
        UpdateAdminAlertLabels();
        LoadLocalAdminAlerts();

        _context.SettingsChanged += async (_, _) =>
        {
            try
            {
                if (!string.Equals(_trackedGameDir, _context.Settings.GameDir, StringComparison.OrdinalIgnoreCase))
                {
                    _trackedGameDir = _context.Settings.GameDir;
                    PeTargetPath = Path.Combine(_context.Settings.GameDir, "rFactor.exe");
                    await InspectGameExeAsync();
                }
            }
            catch (Exception ex)
            {
                PeValidText = _loc.Format("Adm_PeInspectError", ex.Message);
            }
        };

        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsBusy))
            {
                BuildAndSignManifestCommand.NotifyCanExecuteChanged();
            }
        };

        _loc.LanguageChanged += async (_, _) =>
        {
            if (string.Equals(KeySaveStatus, "Keys must be saved OUTSIDE the repository.", StringComparison.Ordinal) ||
                string.Equals(KeySaveStatus, "Anahtarlar depo (repository) DIŞINA kaydedilmelidir.", StringComparison.Ordinal))
            {
                KeySaveStatus = _loc["Adm_KeyOutsideRepoHint"];
            }

            if (string.Equals(ManifestBuildStatus, "Select an Admin Key File to sign manifest.json.", StringComparison.Ordinal) ||
                string.Equals(ManifestBuildStatus, "manifest.json imzalamak için bir Yönetici Anahtar Dosyası seçin.", StringComparison.Ordinal))
            {
                ManifestBuildStatus = _loc["Adm_SelectKeyHint"];
            }

            UpdateAdminAlertLabels();

            try
            {
                await InspectGameExeAsync();
            }
            catch
            {
                // Ignore non-fatal UI refresh error
            }
        };
    }

    private bool IsTurkish => string.Equals(_loc.CurrentLanguage, "tr", StringComparison.OrdinalIgnoreCase);

    private void UpdateAdminAlertLabels()
    {
        if (IsTurkish)
        {
            AdminAlertsHeader = "RFE VE OTURUM YÖNETİCİ UYARILARI (OTOMATİK ATMA KAPALI)";
            AdminAlertsSubtitle = "RFE grafik/performans uyumsuzlukları oyuncuyu asla otomatik atmaz; loglanır ve manuel yönetici incelemesi için burada listelenir.";
            RefreshAlertsLabel = "Uyarıları Yenile";
            ClearAlertsLabel = "Temizle";
            CopyNoticeLabel = "Uyarı Mesajını Kopyala";
            CopyManualKickLabel = "Manuel /kick Kopyala";
        }
        else
        {
            AdminAlertsHeader = "RFE & SESSION ADMIN ALERTS (NO AUTO-KICK)";
            AdminAlertsSubtitle = "RFE graphics/performance mismatches never auto-kick players; they are logged and listed here for manual server admin review.";
            RefreshAlertsLabel = "Refresh Alerts";
            ClearAlertsLabel = "Clear";
            CopyNoticeLabel = "Copy Alert Notice";
            CopyManualKickLabel = "Copy Manual /kick";
        }

        UpdateAlertStatusSummary();
    }

    private void UpdateAlertStatusSummary()
    {
        AdminAlertsStatus = AdminAlerts.Count == 0
            ? (IsTurkish ? "Kayıtlı RFE yönetici uyarısı yok." : "No RFE admin alerts recorded.")
            : (IsTurkish
                ? $"{AdminAlerts.Count} yönetici uyarısı yüklendi (otomatik atma yok; tüm işlemler manuel)."
                : $"{AdminAlerts.Count} admin alert(s) loaded (no auto-kick; all actions remain manual).");
    }

    private void LoadLocalAdminAlerts()
    {
        var merged = new List<AdminAlertRecord>();
        try { merged.AddRange(_companionAlertStore.LoadRecent(150)); } catch { }
        try { merged.AddRange(_auditAlertStore.LoadRecent(150)); } catch { }

        AdminAlerts.Clear();
        foreach (var item in merged
            .GroupBy(a => a.AlertId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(a => a.TimestampUtc)
            .Take(200))
        {
            AdminAlerts.Add(item);
        }

        UpdateAlertStatusSummary();
    }

    [RelayCommand]
    public async Task RefreshAdminAlertsAsync()
    {
        var merged = new List<AdminAlertRecord>();
        try { merged.AddRange(_companionAlertStore.LoadRecent(150)); } catch { }
        try { merged.AddRange(_auditAlertStore.LoadRecent(150)); } catch { }

        var companionUrl = _context.Settings.CompanionUrl?.Trim();
        if (!string.IsNullOrWhiteSpace(companionUrl))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var liveAlerts = await _context.CompanionClient.GetAdminAlertsAsync(companionUrl, cts.Token);
                merged.AddRange(liveAlerts);
            }
            catch
            {
                // Companion API may be offline; local persisted alerts remain available.
            }
        }

        AdminAlerts.Clear();
        foreach (var item in merged
            .GroupBy(a => a.AlertId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(a => a.TimestampUtc)
            .Take(200))
        {
            AdminAlerts.Add(item);
        }

        UpdateAlertStatusSummary();
    }

    [RelayCommand]
    private void ClearAdminAlerts()
    {
        try { _companionAlertStore.Clear(); } catch { }
        try { _auditAlertStore.Clear(); } catch { }
        AdminAlerts.Clear();
        SelectedAdminAlert = null;
        UpdateAlertStatusSummary();
    }

    [RelayCommand]
    private void CopySelectedAlertNotice()
    {
        if (SelectedAdminAlert is null)
        {
            return;
        }

        try
        {
            var notice = RfactorAdminCommandBuilder.BuildRfeMismatchAlertMessage(
                SelectedAdminAlert.DriverName,
                SelectedAdminAlert.Parameter,
                SelectedAdminAlert.ExpectedValue,
                SelectedAdminAlert.ActualValue);
            Clipboard.SetText(notice);
            _context.StatusMessage = IsTurkish
                ? $"Uyarı mesajı kopyalandı: {SelectedAdminAlert.DriverName}"
                : $"Copied admin alert notice for {SelectedAdminAlert.DriverName}.";
        }
        catch (Exception ex)
        {
            _context.StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void CopySelectedManualKick()
    {
        if (SelectedAdminAlert is null)
        {
            return;
        }

        try
        {
            var cmd = RfactorAdminCommandBuilder.BuildKickCommand(SelectedAdminAlert.DriverName);
            Clipboard.SetText(cmd);
            _context.StatusMessage = IsTurkish
                ? $"Manuel sohbet komutu kopyalandı: {cmd}"
                : $"Copied manual chat command: {cmd}";
        }
        catch (Exception ex)
        {
            _context.StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task GenerateAndSaveKeyPairAsync()
    {
        try
        {
            var keyPair = Ed25519CryptoService.GenerateKeyPair();
            var keyFile = AdminKeyFile.FromKeyPair(keyPair);

            var outsideDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rf1Launcher",
                "AdminKeys");
            Directory.CreateDirectory(outsideDir);

            var dlg = new SaveFileDialog
            {
                Title = _loc["Adm_SaveKeyTitle"],
                InitialDirectory = outsideDir,
                FileName = $"league-admin-{keyPair.KeyId}.json",
                Filter = _loc["Ded_KeyFilter"]
            };

            if (dlg.ShowDialog() != true)
            {
                return;
            }

            await keyFile.SaveAsync(dlg.FileName);
            GeneratedKeyId = keyPair.KeyId;
            GeneratedPublicKeyBase64 = keyFile.PublicKeyBase64;
            SigningKeyPath = dlg.FileName;
            _context.Settings.LastAdminKeyPath = dlg.FileName;
            await _context.SaveSettingsAsync();

            KeySaveStatus = _loc.Format("Adm_KeySaved", keyPair.KeyId, dlg.FileName);
            _context.StatusMessage = _loc.Format("Adm_KeyGeneratedStatus", keyPair.KeyId);
        }
        catch (Exception ex)
        {
            KeySaveStatus = _loc.Format("Adm_KeyGenFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void BrowseSigningKey()
    {
        var dlg = new OpenFileDialog
        {
            Title = _loc["Ded_SelectKeyTitle"],
            Filter = _loc["Ded_KeyFilter"]
        };

        if (dlg.ShowDialog() == true)
        {
            SigningKeyPath = dlg.FileName;
        }
    }

    private bool CanBuildAndSign() => !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanBuildAndSign))]
    private async Task BuildAndSignManifestAsync()
    {
        if (_context.IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(SigningKeyPath) || !File.Exists(SigningKeyPath))
        {
            ManifestBuildStatus = _loc["Adm_SelectValidKeyFirst"];
            return;
        }

        var signed = false;
        _context.IsBusy = true;
        try
        {
            var keyFile = await AdminKeyFile.LoadAsync(SigningKeyPath);
            if (string.IsNullOrWhiteSpace(keyFile.PrivateKeyBase64) || string.IsNullOrWhiteSpace(keyFile.PublicKeyBase64))
            {
                ManifestBuildStatus = _loc["Adm_KeyInvalidFormat"];
                return;
            }

            var privateSeed = Convert.FromBase64String(keyFile.PrivateKeyBase64);
            var publicKey = Convert.FromBase64String(keyFile.PublicKeyBase64);
            var derivedPublicKey = Ed25519CryptoService.DerivePublicKey(privateSeed);
            if (!derivedPublicKey.AsSpan().SequenceEqual(publicKey))
            {
                ManifestBuildStatus = _loc["Adm_KeyMismatchError"];
                return;
            }

            var buildOptions = new ManifestBuildOptions(
                GameDir: _context.Settings.GameDir,
                ModId: ModId.Trim(),
                AllowLargeAddressAware: AllowLargeAddressAware,
                IncludeVehicleMas: IncludeVehicleMas);
            var builder = new ManifestBuilder();
            var result = await Task.Run(() => builder.BuildAndSignAsync(buildOptions, privateSeed, publicKey));

            _context.Settings.LastAdminKeyPath = SigningKeyPath;
            await _context.SaveSettingsAsync();

            ManifestBuildStatus = _loc.Format(
                "Adm_ManifestSigned",
                result.Manifest.Entries.Count,
                result.Manifest.SignerKeyId,
                result.ManifestSha256);
            _context.StatusMessage = _loc["Adm_ManifestBuiltStatus"];
            _context.InvalidateVerificationCache();
            signed = true;
        }
        catch (Exception ex)
        {
            ManifestBuildStatus = _loc.Format("Adm_BuildSignFailed", ex.Message);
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

    [RelayCommand]
    public async Task InspectGameExeAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(PeTargetPath))
            {
                PeTargetPath = Path.Combine(_context.Settings.GameDir, "rFactor.exe");
            }

            if (!File.Exists(PeTargetPath))
            {
                PeValidText = _loc["Adm_FileNotFound"];
                PeArchText = "-";
                PeLaaText = "-";
                PeSha256Text = "-";
                PeFileSizeText = "-";
                return;
            }

            var info = await PeHeaderInspector.InspectFileAsync(PeTargetPath);
            PeValidText = info.IsValidPe ? _loc["Adm_ValidPe"] : _loc["Adm_InvalidPe"];
            PeArchText = info.Is32BitX86 ? $"x86 (0x{info.Machine:X4})" : $"0x{info.Machine:X4}";
            PeLaaText = info.IsLargeAddressAware ? _loc["Adm_LaaEnabledVal"] : _loc["Adm_LaaDisabledVal"];
            PeSha256Text = info.Sha256;
            PeFileSizeText = _loc.Format("Adm_BytesFormat", info.FileSize);
        }
        catch (Exception ex)
        {
            PeValidText = _loc.Format("Adm_PeInspectError", ex.Message);
            PeArchText = "-";
            PeLaaText = "-";
            PeSha256Text = "-";
            PeFileSizeText = "-";
        }
    }

    [RelayCommand]
    private async Task BrowsePeFileAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = _loc["Adm_BrowseExeTitle"],
            Filter = _loc["Adm_ExeFilter"]
        };

        if (dlg.ShowDialog() == true)
        {
            PeTargetPath = dlg.FileName;
            await InspectGameExeAsync();
        }
    }
}
