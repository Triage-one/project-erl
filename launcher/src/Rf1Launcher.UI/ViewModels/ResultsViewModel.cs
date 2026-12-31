using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Rf1Launcher.Core.Results;
using Rf1Launcher.UI.Services;

namespace Rf1Launcher.UI.ViewModels;

public sealed partial class ResultsViewModel : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly LocalizationService _loc = LocalizationService.Instance;
    private readonly RaceLogArchiveService _archiveService;
    private readonly string _simResultsUrlConfigPath;
    private bool _disposed;
    private bool _updatingClassFilter;

    public ObservableCollection<RaceLogArchiveEntry> ArchivedLogs { get; } = new();
    public ObservableCollection<RaceLogArchiveEntry> FilteredLogs { get; } = new();
    public ObservableCollection<RaceDriverResult> DriverResults { get; } = new();
    public ObservableCollection<RaceLapRecord> SelectedDriverLaps { get; } = new();
    public ObservableCollection<DriverSwapRecord> SelectedDriverSwaps { get; } = new();
    public ObservableCollection<PitStopRecord> SelectedDriverPitStops { get; } = new();
    public ObservableCollection<RaceStreamEvent> StreamEvents { get; } = new();
    public ObservableCollection<string> AvailableClasses { get; } = new() { "All Classes" };

    [ObservableProperty]
    private RaceLogArchiveEntry? _selectedLog;

    [ObservableProperty]
    private RaceLogMetadata? _selectedMetadata;

    [ObservableProperty]
    private RaceDriverResult? _selectedDriver;

    [ObservableProperty]
    private string _selectedClassFilter = "All Classes";

    [ObservableProperty]
    private RaceChartDataset? _chartData;

    [ObservableProperty]
    private string _savedLogsDirectoryText;

    [ObservableProperty]
    private string _simResultsViewerUrl = SimResultsExporter.DefaultPublicViewerUrl;

    [ObservableProperty]
    private bool _autoWatchEnabled = true;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _phpSnippetPreview = string.Empty;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private bool _hasParseWarning;

    [ObservableProperty]
    private string _parseWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasPositionsRepaired;

    [ObservableProperty]
    private string _positionsRepairedText = string.Empty;

    [ObservableProperty]
    private string _sessionSettingsSummaryText = "-";

    [ObservableProperty]
    private string _overallBestSummaryText = "-";

    [ObservableProperty]
    private string _selectedDriverSummaryText = "-";

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _showValidOnly;

    [ObservableProperty]
    private string _sourceSummaryText = string.Empty;

    [ObservableProperty]
    private bool _hasGameDirWarning;

    [ObservableProperty]
    private string _gameDirWarningText = string.Empty;

    [ObservableProperty]
    private string _selectedDriverTheoreticalText = "-";

    // Live TR/EN localized labels
    [ObservableProperty] private string _headerTitleText = string.Empty;
    [ObservableProperty] private string _archiveFolderLabelText = string.Empty;
    [ObservableProperty] private string _simResultsUrlLabelText = string.Empty;
    [ObservableProperty] private string _autoWatchLabelText = string.Empty;
    [ObservableProperty] private string _scanNowButtonText = string.Empty;
    [ObservableProperty] private string _openFolderButtonText = string.Empty;
    [ObservableProperty] private string _importXmlButtonText = string.Empty;
    [ObservableProperty] private string _copyXmlPathButtonText = string.Empty;
    [ObservableProperty] private string _openSimResultsButtonText = string.Empty;
    [ObservableProperty] private string _exportHtmlButtonText = string.Empty;
    [ObservableProperty] private string _exportCsvButtonText = string.Empty;
    [ObservableProperty] private string _copyPhpSnippetButtonText = string.Empty;
    [ObservableProperty] private string _savedLogsSectionTitleText = string.Empty;
    [ObservableProperty] private string _sessionDetailsSectionTitleText = string.Empty;
    [ObservableProperty] private string _classFilterLabelText = string.Empty;
    [ObservableProperty] private string _searchLabelText = string.Empty;
    [ObservableProperty] private string _validOnlyLabelText = string.Empty;
    [ObservableProperty] private string _driverFilterLabelText = string.Empty;
    [ObservableProperty] private string _colValidText = string.Empty;
    [ObservableProperty] private string _metaDriversText = string.Empty;
    [ObservableProperty] private string _metaMultipliersText = string.Empty;
    [ObservableProperty] private string _noLapPositionDataText = string.Empty;
    [ObservableProperty] private string _noLapGapDataText = string.Empty;
    [ObservableProperty] private string _streamEventsHeaderText = string.Empty;
    [ObservableProperty] private string _pitStopsHeaderText = string.Empty;

    [ObservableProperty] private string _tabStandingsText = string.Empty;
    [ObservableProperty] private string _tabLapsSectorsText = string.Empty;
    [ObservableProperty] private string _tabChartsText = string.Empty;
    [ObservableProperty] private string _tabEventsText = string.Empty;

    [ObservableProperty] private string _colDateText = string.Empty;
    [ObservableProperty] private string _colTrackText = string.Empty;
    [ObservableProperty] private string _colSessionText = string.Empty;
    [ObservableProperty] private string _colDriversText = string.Empty;
    [ObservableProperty] private string _colFileNameText = string.Empty;

    [ObservableProperty] private string _colPosText = string.Empty;
    [ObservableProperty] private string _colDriverText = string.Empty;
    [ObservableProperty] private string _colControlText = string.Empty;
    [ObservableProperty] private string _colCarText = string.Empty;
    [ObservableProperty] private string _colClassText = string.Empty;
    [ObservableProperty] private string _colTeamText = string.Empty;
    [ObservableProperty] private string _colLapsText = string.Empty;
    [ObservableProperty] private string _colGridText = string.Empty;
    [ObservableProperty] private string _colPitsText = string.Empty;
    [ObservableProperty] private string _colBestLapText = string.Empty;
    [ObservableProperty] private string _colTheoreticalText = string.Empty;
    [ObservableProperty] private string _colConsistencyText = string.Empty;
    [ObservableProperty] private string _colCompoundText = string.Empty;
    [ObservableProperty] private string _colFinishTimeText = string.Empty;
    [ObservableProperty] private string _colGapText = string.Empty;
    [ObservableProperty] private string _colStatusText = string.Empty;

    [ObservableProperty] private string _colLapNumText = string.Empty;
    [ObservableProperty] private string _colLapTimeText = string.Empty;
    [ObservableProperty] private string _colS1Text = string.Empty;
    [ObservableProperty] private string _colS2Text = string.Empty;
    [ObservableProperty] private string _colS3Text = string.Empty;
    [ObservableProperty] private string _colFuelText = string.Empty;
    [ObservableProperty] private string _colPitFlagText = string.Empty;

    [ObservableProperty] private string _colEventTypeText = string.Empty;
    [ObservableProperty] private string _colEventTimeText = string.Empty;
    [ObservableProperty] private string _colEventDriverText = string.Empty;
    [ObservableProperty] private string _colEventDescText = string.Empty;

    [ObservableProperty] private string _metaSessionText = string.Empty;
    [ObservableProperty] private string _metaDateText = string.Empty;
    [ObservableProperty] private string _metaTrackText = string.Empty;
    [ObservableProperty] private string _metaServerText = string.Empty;
    [ObservableProperty] private string _metaGameText = string.Empty;
    [ObservableProperty] private string _metaFinishText = string.Empty;
    [ObservableProperty] private string _positionChartTitleText = string.Empty;
    [ObservableProperty] private string _gapChartTitleText = string.Empty;

    public ResultsViewModel(LauncherContext context)
    {
        _context = context;
        var savedLogsDir = Path.Combine(LauncherSettingsStore.AppDataDirectory, "SavedLogs");
        SavedLogsDirectoryText = savedLogsDir;
        _simResultsUrlConfigPath = Path.Combine(savedLogsDir, "simresults-url.txt");
        _archiveService = new RaceLogArchiveService(savedLogsDir);

        LoadSavedViewerUrl();
        RefreshLocalizedStrings();

        _loc.LanguageChanged += OnLanguageChanged;
        _archiveService.LogsUpdated += OnArchiveLogsUpdated;
        _context.SettingsChanged += (_, _) =>
        {
            if (!_disposed && AutoWatchEnabled)
            {
                StartWatcher();
            }
        };
        _context.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherContext.IsGameRunning) && !_disposed)
            {
                _archiveService.SetPaused(_context.IsGameRunning);
                if (!_context.IsGameRunning && AutoWatchEnabled)
                {
                    _ = ScanNowAsync();
                }
            }
        };
    }

    private bool IsTurkish => string.Equals(_loc.CurrentLanguage, "tr", StringComparison.OrdinalIgnoreCase);

    private string Tr(string tr, string en) => IsTurkish ? tr : en;

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshLocalizedStrings();

    private void RefreshLocalizedStrings()
    {
        HeaderTitleText = Tr("KALICI YARIŞ KAYITLARI VE YEREL SIMRESULTS ANALİZİ", "PERSISTENT RACE LOGS & LOCAL SIMRESULTS ANALYTICS");
        ArchiveFolderLabelText = Tr("Arşiv Klasörü", "Archive Folder");
        SimResultsUrlLabelText = Tr("SimResults URL", "SimResults URL");
        AutoWatchLabelText = Tr("Otomatik İzle (UserData/LOG/Results)", "Auto-Watch (UserData/LOG/Results)");
        ScanNowButtonText = Tr("LOGLARI TARA", "SCAN LOGS");
        OpenFolderButtonText = Tr("KLASÖRÜ AÇ", "OPEN FOLDER");
        ImportXmlButtonText = Tr("XML İÇE AKTAR...", "IMPORT XML...");
        CopyXmlPathButtonText = Tr("XML YOLU", "COPY XML PATH");
        OpenSimResultsButtonText = Tr("SIMRESULTS.NET", "OPEN SIMRESULTS.NET");
        ExportHtmlButtonText = Tr("HTML", "EXPORT HTML");
        ExportCsvButtonText = Tr("CSV DIŞA AKTAR", "EXPORT CSV");
        CopyPhpSnippetButtonText = Tr("PHP", "PHP SNIPPET");
        SavedLogsSectionTitleText = Tr("OTURUMLAR", "SESSIONS");
        SessionDetailsSectionTitleText = Tr("OTURUM ÖZETİ & ANALİZ", "SESSION OVERVIEW & ANALYTICS");
        ClassFilterLabelText = Tr("Sınıf:", "Class:");
        SearchLabelText = Tr("Ara:", "Filter:");
        ValidOnlyLabelText = Tr("Sadece geçerli", "Valid only");
        DriverFilterLabelText = Tr("Sürücü:", "Driver:");
        ColValidText = Tr("Durum", "OK");
        MetaDriversText = Tr("Sürücü", "Drivers");
        MetaMultipliersText = Tr("Ayarlar", "Rules");
        NoLapPositionDataText = Tr("Bu oturum için tur pozisyon verisi bulunmuyor.", "No lap position data available for this session.");
        NoLapGapDataText = Tr("Bu oturum için tur süre/fark verisi bulunmuyor.", "No elapsed time gap data available for this session.");
        StreamEventsHeaderText = Tr("OLAYLAR, CEZALAR VE SOHBET", "INCIDENTS, PENALTIES & CHAT");
        PitStopsHeaderText = Tr("SEÇİLİ SÜRÜCÜ PİT STOPLARI", "SELECTED DRIVER PIT STOPS");

        TabStandingsText = Tr("Sıralama", "Standings");
        TabLapsSectorsText = Tr("Turlar & Sektörler", "Laps & Sectors");
        TabChartsText = Tr("Grafikler (Pozisyon / Fark)", "Charts (Position / Gap)");
        TabEventsText = Tr("Olaylar / Pit / Sohbet", "Incidents / Pits / Chat");

        ColDateText = Tr("Tarih", "Date");
        ColTrackText = Tr("Pist", "Track");
        ColSessionText = Tr("Oturum", "Session");
        ColDriversText = Tr("Sürücü", "Drivers");
        ColFileNameText = Tr("Dosya Adı", "File Name");

        ColPosText = Tr("Sıra", "Pos");
        ColDriverText = Tr("Sürücü", "Driver");
        ColControlText = Tr("Tip", "Ctrl");
        ColCarText = Tr("Araç", "Car");
        ColClassText = Tr("Sınıf", "Class");
        ColTeamText = Tr("Takım", "Team");
        ColLapsText = Tr("Tur", "Laps");
        ColGridText = "Grid";
        ColPitsText = "Pit";
        ColBestLapText = Tr("En İyi Tur", "Best Lap");
        ColTheoreticalText = Tr("Teorik En İyi", "Theoretical");
        ColConsistencyText = Tr("Tutarlılık", "Consistency");
        ColCompoundText = Tr("Lastik", "Compound");
        ColFinishTimeText = Tr("Bitiş / Süre", "Finish / Time");
        ColGapText = Tr("Fark", "Gap");
        ColStatusText = Tr("Durum", "Status");

        ColLapNumText = Tr("Tur", "Lap");
        ColLapTimeText = Tr("Tur Süresi", "Lap Time");
        ColS1Text = "S1";
        ColS2Text = "S2";
        ColS3Text = "S3";
        ColFuelText = Tr("Yakıt", "Fuel");
        ColPitFlagText = "Pit";

        ColEventTypeText = Tr("Tür", "Type");
        ColEventTimeText = Tr("Zaman", "Time");
        ColEventDriverText = Tr("Sürücü", "Driver");
        ColEventDescText = Tr("Açıklama", "Details");

        MetaSessionText = Tr("Oturum", "Session");
        MetaDateText = Tr("Tarih", "Date");
        MetaTrackText = Tr("Pist", "Track");
        MetaServerText = Tr("Sunucu", "Server");
        MetaGameText = Tr("Oyun", "Game");
        MetaFinishText = Tr("Durum", "Finish");
        PositionChartTitleText = Tr("TUR BAZLI POZİSYON GRAFİĞİ", "POSITION BY LAP");
        GapChartTitleText = Tr("LİDERE FARK GRAFİĞİ (SANİYE)", "GAP TO LEADER BY LAP (SECONDS)");
        PositionsRepairedText = Tr(
            "Not: rFactor XML içindeki bozuk/eksik sıra numaraları tur ve süre verilerinden otomatik onarıldı.",
            "Note: Corrupted/missing positions in rFactor XML were automatically repaired from laps & finish times.");

        if (string.IsNullOrWhiteSpace(StatusText))
        {
            StatusText = Tr("Hazır", "Ready");
        }

        UpdateSourceSummary();
    }

    public async Task InitializeAsync()
    {
        try
        {
            await _archiveService.RepairAndReindexExistingAsync();
        }
        catch
        {
            // Non-fatal; ScanNowAsync will also repair/reload
        }

        await ScanNowAsync();
        if (AutoWatchEnabled)
        {
            StartWatcher();
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyLogFilters();

    partial void OnShowValidOnlyChanged(bool value) => ApplyLogFilters();

    public void StartWatcher()
    {
        if (_disposed)
        {
            return;
        }

        _archiveService.StartWatching(GetSourceDirectories());
        AutoWatchEnabled = true;
    }

    partial void OnSelectedLogChanged(RaceLogArchiveEntry? value)
    {
        LoadSelectedLogPreview(value);
    }

    partial void OnSelectedClassFilterChanged(string value)
    {
        if (_updatingClassFilter || SelectedMetadata is null)
        {
            return;
        }

        ApplyClassFilterAndRefresh(value);
    }

    partial void OnSelectedDriverChanged(RaceDriverResult? value)
    {
        RefreshSelectedDriverDetails(value);
    }

    partial void OnSimResultsViewerUrlChanged(string value)
    {
        SaveViewerUrl(value);
    }

    [RelayCommand]
    private async Task ScanNowAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        try
        {
            StatusText = Tr("Yarış kayıtları taranıyor...", "Scanning race logs...");
            var repairedExisting = await _archiveService.RepairAndReindexExistingAsync();
            var scanResult = await _archiveService.ScanAndArchiveAsync(GetSourceDirectories());
            await ReloadEntriesAsync();
            UpdateSourceSummary();

            var totalRepaired = repairedExisting + scanResult.Repaired;
            StatusText = totalRepaired > 0
                ? Tr(
                    $"Tarama: {scanResult.NewlyArchived} yeni, {totalRepaired} onarıldı (Toplam: {ArchivedLogs.Count}).",
                    $"Scan: {scanResult.NewlyArchived} new, {totalRepaired} repaired (Total: {ArchivedLogs.Count}).")
                : Tr(
                    $"Tarama tamamlandı: {scanResult.NewlyArchived} yeni, {scanResult.SkippedDuplicates} arşivli (Toplam: {ArchivedLogs.Count}).",
                    $"Scan complete: {scanResult.NewlyArchived} new, {scanResult.SkippedDuplicates} archived (Total: {ArchivedLogs.Count}).");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"Tarama hatası: {ex.Message}", $"Scan failed: {ex.Message}");
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void OpenSavedLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(_archiveService.SavedLogsDirectory);
            Process.Start(new ProcessStartInfo(_archiveService.SavedLogsDirectory)
            {
                UseShellExecute = true
            });
            StatusText = Tr("SavedLogs klasörü açıldı.", "Opened SavedLogs folder.");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"Klasör açılamadı: {ex.Message}", $"Could not open folder: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ImportXmlAsync()
    {
        var initialDir = GetSourceDirectories().FirstOrDefault(Directory.Exists)
                         ?? _archiveService.SavedLogsDirectory;
        var dialog = new OpenFileDialog
        {
            Title = Tr("rFactor XML Yarış Kaydı Seç", "Import rFactor XML Race Log"),
            Filter = "rFactor XML Logs (*.xml)|*.xml|All Files (*.*)|*.*",
            InitialDirectory = initialDir
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var entry = await _archiveService.ImportFileAsync(dialog.FileName);
            await ReloadEntriesAsync();
            UpdateSourceSummary();
            if (entry is not null)
            {
                SelectedLog = FilteredLogs.FirstOrDefault(e => e.Id == entry.Id)
                              ?? ArchivedLogs.FirstOrDefault(e => e.Id == entry.Id);
                StatusText = Tr(
                    $"XML içe aktarıldı: {entry.DisplayTrack} ({entry.DriverCount} sürücü)",
                    $"Imported XML: {entry.DisplayTrack} ({entry.DriverCount} drivers)");
            }
        }
        catch (Exception ex)
        {
            StatusText = Tr($"XML içe aktarılamadı: {ex.Message}", $"Import failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void CopyXmlPath()
    {
        if (SelectedLog is null || !File.Exists(SelectedLog.ArchivedPath))
        {
            StatusText = Tr("Önce geçerli bir yarış kaydı seçin.", "Select a valid archived race log first.");
            return;
        }

        try
        {
            Clipboard.SetText(SelectedLog.ArchivedPath);
            StatusText = Tr($"XML yolu panoya kopyalandı: {SelectedLog.ArchivedFileName}", $"Copied XML path: {SelectedLog.ArchivedFileName}");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"Panoya kopyalanamadı: {ex.Message}", $"Clipboard copy failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenInSimResults()
    {
        var (isValid, resolvedUrl, warning) = SimResultsExporter.BuildViewerUrl(SimResultsViewerUrl);
        if (!isValid)
        {
            SimResultsViewerUrl = resolvedUrl;
        }

        if (SelectedLog is not null && File.Exists(SelectedLog.ArchivedPath))
        {
            try
            {
                Clipboard.SetText(SelectedLog.ArchivedPath);
            }
            catch
            {
                // Ignore clipboard lock; browser launch still proceeds.
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo(resolvedUrl)
            {
                UseShellExecute = true
            });

            StatusText = warning is not null
                ? warning
                : Tr(
                    "SimResults açıldı (seçili XML yolu panoya kopyalandı).",
                    "Opened SimResults (selected XML path copied to clipboard).");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"Tarayıcı açılamadı: {ex.Message}", $"Failed to open browser: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportHtmlSummaryAsync()
    {
        if (SelectedMetadata is null)
        {
            StatusText = Tr("Önce bir yarış kaydı seçin.", "Select a race log first.");
            return;
        }

        var defaultFileName = $"{Path.GetFileNameWithoutExtension(SelectedMetadata.FileName)}_summary.html";
        var dialog = new SaveFileDialog
        {
            Title = Tr("HTML Yarış Özeti Kaydet", "Save HTML Race Summary"),
            Filter = "HTML Files (*.html)|*.html|All Files (*.*)|*.*",
            InitialDirectory = _archiveService.SavedLogsDirectory,
            FileName = defaultFileName
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await SimResultsExporter.ExportHtmlReportAsync(SelectedMetadata, dialog.FileName);
            StatusText = Tr($"HTML özeti kaydedildi: {Path.GetFileName(dialog.FileName)}", $"Exported HTML summary: {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"HTML dışa aktarılamadı: {ex.Message}", $"HTML export failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        if (SelectedMetadata is null)
        {
            StatusText = Tr("Önce bir yarış kaydı seçin.", "Select a race log first.");
            return;
        }

        var baseName = Path.GetFileNameWithoutExtension(SelectedMetadata.FileName);
        var dialog = new SaveFileDialog
        {
            Title = Tr("CSV Sıralama ve Tur Verisi Kaydet", "Save CSV Standings & Laps"),
            Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*",
            InitialDirectory = _archiveService.SavedLogsDirectory,
            FileName = $"{baseName}_standings.csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var classFilter = string.Equals(SelectedClassFilter, "All Classes", StringComparison.OrdinalIgnoreCase)
                ? null
                : SelectedClassFilter;

            await SimResultsCsvExporter.ExportStandingsCsvAsync(SelectedMetadata, dialog.FileName, classFilter);

            var lapsPath = Path.Combine(
                Path.GetDirectoryName(dialog.FileName) ?? _archiveService.SavedLogsDirectory,
                $"{Path.GetFileNameWithoutExtension(dialog.FileName)}_laps.csv");
            await SimResultsCsvExporter.ExportLapsCsvAsync(SelectedMetadata, lapsPath, classFilter);

            StatusText = Tr(
                $"CSV dışa aktarıldı: {Path.GetFileName(dialog.FileName)} + _laps.csv",
                $"Exported CSV: {Path.GetFileName(dialog.FileName)} + _laps.csv");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"CSV dışa aktarılamadı: {ex.Message}", $"CSV export failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void CopyPhpSnippet()
    {
        if (string.IsNullOrWhiteSpace(PhpSnippetPreview))
        {
            StatusText = Tr("Önce bir yarış kaydı seçin.", "Select a race log first.");
            return;
        }

        try
        {
            Clipboard.SetText(PhpSnippetPreview);
            StatusText = Tr("mauserrifle/simresults PHP kodu panoya kopyalandı.", "Copied mauserrifle/simresults PHP snippet to clipboard.");
        }
        catch (Exception ex)
        {
            StatusText = Tr($"Panoya kopyalanamadı: {ex.Message}", $"Clipboard copy failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ToggleAutoWatch()
    {
        if (AutoWatchEnabled)
        {
            StartWatcher();
            StatusText = Tr("Otomatik klasör izleme etkin.", "Auto-watch enabled.");
        }
        else
        {
            _archiveService.StopWatching();
            StatusText = Tr("Otomatik klasör izleme durduruldu.", "Auto-watch stopped.");
        }
    }

    private async Task ReloadEntriesAsync()
    {
        var previousSelectedId = SelectedLog?.Id;
        var entries = await _archiveService.GetArchivedLogsAsync();

        ArchivedLogs.Clear();
        foreach (var entry in entries)
        {
            ArchivedLogs.Add(entry);
        }

        ApplyLogFilters(previousSelectedId);
        UpdateSourceSummary();
    }

    private void ApplyLogFilters(string? preferredId = null)
    {
        var targetId = preferredId ?? SelectedLog?.Id;
        var query = SearchText?.Trim() ?? string.Empty;

        FilteredLogs.Clear();
        foreach (var entry in ArchivedLogs)
        {
            if (ShowValidOnly && (!entry.IsValid || entry.DriverCount == 0))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query))
            {
                var matches = entry.DisplayTrack.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || entry.TrackVenue.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || entry.TrackEvent.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || entry.SessionType.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || entry.OriginalFileName.Contains(query, StringComparison.OrdinalIgnoreCase)
                              || entry.ArchivedFileName.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!matches)
                {
                    continue;
                }
            }

            FilteredLogs.Add(entry);
        }

        SelectedLog = (targetId is not null
                          ? FilteredLogs.FirstOrDefault(e => e.Id == targetId)
                          : null)
                      ?? FilteredLogs.FirstOrDefault();
    }

    private void UpdateSourceSummary()
    {
        var gameDir = _context.Settings.GameDir;
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            HasGameDirWarning = true;
            GameDirWarningText = Tr(
                "Oyun klasörü (GameDir) bulunamadı. Ayarlar sekmesinden rFactor klasörünü seçin veya 'XML İçe Aktar' ile dosya açın.",
                "GameDir not found. Select your rFactor folder in Settings or use 'Import XML...' to load a log.");
            SourceSummaryText = $"UserData\\LOG\\Results: N/A | SavedLogs: {ArchivedLogs.Count}";
            return;
        }

        var resultsDir = Path.Combine(gameDir, "UserData", "LOG", "Results");
        var liveXmlCount = 0;
        if (Directory.Exists(resultsDir))
        {
            try
            {
                liveXmlCount = Directory.GetFiles(resultsDir, "*.xml", SearchOption.TopDirectoryOnly).Length;
            }
            catch
            {
                liveXmlCount = 0;
            }
        }

        HasGameDirWarning = false;
        GameDirWarningText = string.Empty;
        SourceSummaryText = $"UserData\\LOG\\Results: {liveXmlCount} XML | SavedLogs: {ArchivedLogs.Count}";
    }

    private void LoadSelectedLogPreview(RaceLogArchiveEntry? entry)
    {
        DriverResults.Clear();
        SelectedDriverLaps.Clear();
        SelectedDriverSwaps.Clear();
        SelectedDriverPitStops.Clear();
        StreamEvents.Clear();

        if (entry is null)
        {
            SelectedMetadata = null;
            SelectedDriver = null;
            ChartData = null;
            HasSelection = false;
            HasParseWarning = false;
            HasPositionsRepaired = false;
            ParseWarningText = string.Empty;
            PhpSnippetPreview = string.Empty;
            SessionSettingsSummaryText = "-";
            OverallBestSummaryText = "-";
            SelectedDriverSummaryText = "-";
            return;
        }

        var metadata = RaceLogParser.ParseFile(entry.ArchivedPath, entry.ArchivedPath);
        SelectedMetadata = metadata;
        HasSelection = true;
        HasParseWarning = !string.IsNullOrWhiteSpace(metadata.ParseWarning);
        ParseWarningText = metadata.ParseWarning ?? string.Empty;
        HasPositionsRepaired = metadata.PositionsRepaired;
        PhpSnippetPreview = SimResultsExporter.GeneratePhpImportSnippet(entry.ArchivedPath);

        SessionSettingsSummaryText = BuildSessionSettingsSummary(metadata);
        OverallBestSummaryText = BuildOverallBestSummary(metadata);

        if (metadata.StreamEvents is not null)
        {
            foreach (var ev in metadata.StreamEvents)
            {
                StreamEvents.Add(ev);
            }
        }

        _updatingClassFilter = true;
        try
        {
            AvailableClasses.Clear();
            AvailableClasses.Add("All Classes");
            if (metadata.VehicleClasses is not null)
            {
                foreach (var cls in metadata.VehicleClasses)
                {
                    AvailableClasses.Add(cls);
                }
            }

            SelectedClassFilter = "All Classes";
        }
        finally
        {
            _updatingClassFilter = false;
        }

        ApplyClassFilterAndRefresh("All Classes");
    }

    private void ApplyClassFilterAndRefresh(string classFilter)
    {
        if (SelectedMetadata is null)
        {
            return;
        }

        var previousDriverName = SelectedDriver?.DriverName;
        var filtered = SimResultsAnalyzer.FilterAndRankByClass(SelectedMetadata, classFilter);

        DriverResults.Clear();
        foreach (var driver in filtered)
        {
            DriverResults.Add(driver);
        }

        ChartData = SimResultsAnalyzer.BuildChartData(filtered);

        SelectedDriver = (previousDriverName is not null
                             ? DriverResults.FirstOrDefault(d => d.DriverName == previousDriverName)
                             : null)
                         ?? DriverResults.FirstOrDefault();
    }

    private void RefreshSelectedDriverDetails(RaceDriverResult? driver)
    {
        SelectedDriverLaps.Clear();
        SelectedDriverSwaps.Clear();
        SelectedDriverPitStops.Clear();

        if (driver is null)
        {
            SelectedDriverSummaryText = "-";
            SelectedDriverTheoreticalText = "-";
            return;
        }

        if (driver.LapRecords is not null)
        {
            foreach (var lap in driver.LapRecords)
            {
                SelectedDriverLaps.Add(lap);
            }
        }

        if (driver.Swaps is not null)
        {
            foreach (var swap in driver.Swaps)
            {
                SelectedDriverSwaps.Add(swap);
            }
        }

        if (driver.PitStopEvents is not null)
        {
            foreach (var pit in driver.PitStopEvents)
            {
                SelectedDriverPitStops.Add(pit);
            }
        }

        var fuelText = driver.FuelStats is not null
            ? $"Fuel: {driver.FuelStats.StartFuelFormatted} -> {driver.FuelStats.EndFuelFormatted} ({driver.FuelStats.AverageFuelFormatted})"
            : "Fuel: -";
        var swapsText = driver.Swaps is { Count: > 0 }
            ? $" | Swaps: {string.Join(", ", driver.Swaps.Select(s => s.DriverName))}"
            : string.Empty;

        SelectedDriverSummaryText =
            $"{driver.DriverName} ({driver.ControlType}) | Best: {driver.BestLapTime} | Theo: {driver.TheoreticalBestFormatted} | Consistency: {driver.ConsistencyFormatted} | {fuelText}{swapsText}";
        SelectedDriverTheoreticalText = Tr(
            $"Teorik En İyi: {driver.TheoreticalBestFormatted}   |   Kişisel En İyi: {driver.BestLapTime}   |   Tutarlılık: {driver.ConsistencyFormatted}   |   {fuelText}",
            $"Theoretical Best: {driver.TheoreticalBestFormatted}   |   Personal Best: {driver.BestLapTime}   |   Consistency: {driver.ConsistencyFormatted}   |   {fuelText}");
    }

    private static string BuildSessionSettingsSummary(RaceLogMetadata metadata)
    {
        var s = metadata.SessionSettings;
        if (s is null)
        {
            return "-";
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.Setting))
        {
            parts.Add(s.Setting);
        }

        if (s.RaceLaps is > 0)
        {
            parts.Add($"Laps: {s.RaceLaps}");
        }

        if (s.RaceTimeMinutes is > 0)
        {
            parts.Add($"Time: {s.RaceTimeMinutes}m");
        }

        if (!string.IsNullOrWhiteSpace(s.FuelMult))
        {
            parts.Add($"Fuel: {s.FuelMult}");
        }

        if (!string.IsNullOrWhiteSpace(s.TireMult))
        {
            parts.Add($"Tire: {s.TireMult}");
        }

        if (!string.IsNullOrWhiteSpace(s.DamageMult))
        {
            parts.Add($"Dmg: {s.DamageMult}");
        }

        if (!string.IsNullOrWhiteSpace(s.FlagRules))
        {
            parts.Add($"Flags: {s.FlagRules}");
        }

        return parts.Count > 0 ? string.Join(" | ", parts) : "-";
    }

    private static string BuildOverallBestSummary(RaceLogMetadata metadata)
    {
        if (metadata.OverallBestLapSeconds is null && metadata.OverallTheoreticalBestSeconds is null)
        {
            return "-";
        }

        var bestPart = metadata.OverallBestLapSeconds.HasValue
            ? $"Overall Best: {metadata.OverallBestLapFormatted} ({metadata.OverallBestLapDriver})"
            : "Overall Best: -";
        var theoPart = metadata.OverallTheoreticalBestSeconds.HasValue
            ? $"Theoretical: {metadata.OverallTheoreticalBestFormatted}"
            : "Theoretical: -";
        return $"{bestPart} | {theoPart}";
    }

    private IReadOnlyList<string> GetSourceDirectories()
    {
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(_context.Settings.GameDir) && Directory.Exists(_context.Settings.GameDir))
        {
            var resultsDir = Path.Combine(_context.Settings.GameDir, "UserData", "LOG", "Results");
            try
            {
                Directory.CreateDirectory(resultsDir);
            }
            catch
            {
                // Non-fatal if GameDir is read-only
            }
            dirs.Add(resultsDir);
        }

        var dedicatedRuntime = _context.DedicatedSupervisor.ActiveRuntimeDirectory;
        if (!string.IsNullOrWhiteSpace(dedicatedRuntime) && Directory.Exists(dedicatedRuntime))
        {
            var dedResultsDir = Path.Combine(dedicatedRuntime, "UserData", "LOG", "Results");
            try
            {
                Directory.CreateDirectory(dedResultsDir);
            }
            catch
            {
                // Non-fatal
            }
            dirs.Add(dedResultsDir);
        }

        return dirs;
    }

    private void OnArchiveLogsUpdated(object? sender, ArchiveScanResult e)
    {
        Application.Current?.Dispatcher?.BeginInvoke(async () =>
        {
            if (_disposed)
            {
                return;
            }

            await ReloadEntriesAsync();
            StatusText = Tr(
                $"Yeni yarış kaydı otomatik arşivlendi ({e.NewlyArchived} dosya).",
                $"Auto-archived {e.NewlyArchived} new race log(s).");
        });
    }

    private void LoadSavedViewerUrl()
    {
        try
        {
            if (File.Exists(_simResultsUrlConfigPath))
            {
                var raw = File.ReadAllText(_simResultsUrlConfigPath).Trim();
                var (isValid, resolved, _) = SimResultsExporter.BuildViewerUrl(raw);
                SimResultsViewerUrl = isValid ? resolved : SimResultsExporter.DefaultPublicViewerUrl;
            }
        }
        catch
        {
            SimResultsViewerUrl = SimResultsExporter.DefaultPublicViewerUrl;
        }
    }

    private void SaveViewerUrl(string url)
    {
        try
        {
            Directory.CreateDirectory(_archiveService.SavedLogsDirectory);
            File.WriteAllText(_simResultsUrlConfigPath, url?.Trim() ?? string.Empty, new UTF8Encoding(false));
        }
        catch
        {
            // Non-fatal
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.LanguageChanged -= OnLanguageChanged;
        _archiveService.LogsUpdated -= OnArchiveLogsUpdated;
        _archiveService.Dispose();
    }
}
