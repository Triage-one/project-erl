using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class IntegrityViewModel : ObservableObject
{
    private static readonly string[] CategoryKeys =
        ["All", "CoreBinary", "RootDll", "Plugin", "ModConfig", "Physics", "Vehicle", "Track"];

    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private readonly List<ManifestFileEntry> _allEntries = new();
    private int _refreshRevision;

    public ObservableCollection<ManifestFileEntry> FilteredEntries { get; } = new();
    public ObservableCollection<IntegrityViolation> Violations { get; } = new();
    public ObservableCollection<string> ApprovedRootDlls { get; } = new();
    public ObservableCollection<string> ApprovedPlugins { get; } = new();
    public ObservableCollection<string> CategoryFilters { get; } = new();

    [ObservableProperty]
    private int _selectedCategoryIndex;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    private string _repairStatusText = string.Empty;

    public IntegrityViewModel(LauncherContext context)
    {
        _context = context;
        _summaryText = _loc["Int_InitialSummary"];
        PopulateCategoryFilters();

        _context.IntegrityUpdated += async (_, _) =>
        {
            try
            {
                await RefreshDisplayAsync();
            }
            catch (Exception ex)
            {
                _context.StatusMessage = _loc.Format("Status_RefreshFailed", ex.Message);
            }
        };

        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsBusy))
            {
                VerifyNowCommand.NotifyCanExecuteChanged();
                RepairFromVaultCommand.NotifyCanExecuteChanged();
            }
        };

        _loc.LanguageChanged += (_, _) =>
        {
            PopulateCategoryFilters();
            UpdateSummaryFromLastGate();
        };
    }

    private void PopulateCategoryFilters()
    {
        var savedIndex = SelectedCategoryIndex;
        CategoryFilters.Clear();
        foreach (var key in CategoryKeys)
        {
            CategoryFilters.Add(_loc[$"Int_Cat_{key}"]);
        }

        SelectedCategoryIndex = Math.Clamp(savedIndex, 0, CategoryFilters.Count - 1);
    }

    partial void OnSelectedCategoryIndexChanged(int value)
    {
        ApplyCategoryFilter();
    }

    private void UpdateSummaryFromLastGate()
    {
        if (_context.LastGateResult is not null)
        {
            SummaryText = _context.LastGateResult.Passed
                ? _loc.Format("Int_VerifiedSummary", _context.LastGateResult.VerifiedFileCount)
                : _loc.Format("Int_MismatchSummary", _context.LastGateResult.Violations.Count);
        }
        else
        {
            SummaryText = _loc["Int_InitialSummary"];
        }
    }

    public async Task RefreshDisplayAsync()
    {
        var revision = Interlocked.Increment(ref _refreshRevision);

        var gameDir = _context.Settings.GameDir;
        ManifestVerificationResult? verify = null;

        if (Directory.Exists(gameDir))
        {
            var manifestPath = Path.Combine(gameDir, "manifest.json");
            var sigPath = Path.Combine(gameDir, "manifest.sig");
            if (File.Exists(manifestPath) && File.Exists(sigPath))
            {
                try
                {
                    verify = await ManifestVerifier.VerifyFilesAsync(
                        manifestPath,
                        sigPath,
                        LauncherTrustStore.GetPinnedPublicKeyBytes());
                }
                catch
                {
                    verify = null;
                }
            }
        }

        // Discard stale results if a newer refresh started while awaiting verification
        if (revision != _refreshRevision)
        {
            return;
        }

        Violations.Clear();
        if (_context.LastGateResult is not null)
        {
            foreach (var v in _context.LastGateResult.Violations)
            {
                Violations.Add(v);
            }
        }
        UpdateSummaryFromLastGate();

        _allEntries.Clear();
        ApprovedRootDlls.Clear();
        ApprovedPlugins.Clear();

        if (verify is { IsValid: true, Manifest: not null })
        {
            _allEntries.AddRange(verify.Manifest.Entries);

            if (verify.Manifest.Policy?.RootDllAllowlist is not null)
            {
                foreach (var dll in verify.Manifest.Policy.RootDllAllowlist)
                {
                    ApprovedRootDlls.Add(dll);
                }
            }

            foreach (var plugin in verify.Manifest.Entries.Where(e => e.Category == ManifestFileCategory.Plugin))
            {
                ApprovedPlugins.Add(plugin.RelativePath);
            }
        }

        ApplyCategoryFilter();
    }

    private void ApplyCategoryFilter()
    {
        FilteredEntries.Clear();
        var idx = Math.Clamp(SelectedCategoryIndex, 0, CategoryKeys.Length - 1);
        var selectedKey = CategoryKeys[idx];
        var filterAll = string.Equals(selectedKey, "All", StringComparison.OrdinalIgnoreCase);

        foreach (var entry in _allEntries)
        {
            if (filterAll || string.Equals(entry.Category.ToString(), selectedKey, StringComparison.OrdinalIgnoreCase))
            {
                FilteredEntries.Add(entry);
            }
        }
    }

    private bool CanRunWhenNotBusy() => !_context.IsBusy;

    [RelayCommand(CanExecute = nameof(CanRunWhenNotBusy))]
    private async Task VerifyNowAsync()
    {
        // RunVerificationAsync already raises IntegrityUpdated, which triggers a single revision-guarded RefreshDisplayAsync.
        await _context.RunVerificationAsync(acquireLocks: false);
    }

    [RelayCommand(CanExecute = nameof(CanRunWhenNotBusy))]
    private async Task RepairFromVaultAsync()
    {
        if (_context.IsBusy)
        {
            return;
        }

        if (!Directory.Exists(_context.Settings.VaultDir))
        {
            RepairStatusText = _loc["Int_VaultNotExist"];
            return;
        }

        var repaired = false;
        _context.IsBusy = true;
        try
        {
            var vaultDir = _context.Settings.VaultDir;
            var gameDir = _context.Settings.GameDir;
            await Task.Run(() => _context.VaultService.RestoreBinaryFromVaultAsync(
                vaultDir,
                gameDir,
                "rFactor.exe"));

            RepairStatusText = _loc["Int_RestoredExe"];
            _context.StatusMessage = RepairStatusText;
            repaired = true;
        }
        catch (Exception ex)
        {
            RepairStatusText = _loc.Format("Int_RepairFailed", ex.Message);
            _context.StatusMessage = RepairStatusText;
        }
        finally
        {
            _context.IsBusy = false;
        }

        if (repaired)
        {
            await _context.RunVerificationAsync(acquireLocks: false);
        }
    }
}
