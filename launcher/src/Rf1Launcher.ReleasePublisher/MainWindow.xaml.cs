using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Rf1Launcher.ReleasePublisher.Services;

namespace Rf1Launcher.ReleasePublisher;

public partial class MainWindow : Window
{
    private readonly ReleasePublisherService _publisherService = new();
    private readonly List<string> _extraAssetPaths = [];
    private CancellationTokenSource? _operationCts;
    private bool _stagingDirManuallyEdited;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        StagingDirTextBox.Text = ReleasePublisherService.GetDefaultStagingDirectory(VersionTagTextBox.Text);
        StagingDirTextBox.TextChanged += (_, _) =>
        {
            if (StagingDirTextBox.IsKeyboardFocusWithin)
            {
                _stagingDirManuallyEdited = true;
            }
        };

        TryLoadSavedPatOnStartup();
        AppendLog("Release Publisher ready. Target repo: " + RepoTextBox.Text);
    }

    protected override void OnClosed(EventArgs e)
    {
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _publisherService.Dispose();
        base.OnClosed(e);
    }

    private void TryLoadSavedPatOnStartup()
    {
        try
        {
            var saved = GitHubCredentialStore.LoadPat();
            if (!string.IsNullOrWhiteSpace(saved))
            {
                GitHubPatBox.Password = saved;
                PatStatusText.Text = "PAT: Loaded from Windows Credential Manager";
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Credential Manager check skipped: {ex.Message}");
        }
    }

    private void VersionTagTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_stagingDirManuallyEdited && StagingDirTextBox is not null)
        {
            StagingDirTextBox.Text = ReleasePublisherService.GetDefaultStagingDirectory(VersionTagTextBox.Text);
        }
    }

    private void BrowseLauncherFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Launcher Build Output Folder"
        };
        if (dialog.ShowDialog(this) == true)
        {
            LauncherPathTextBox.Text = dialog.FolderName;
            AppendLog($"Selected launcher build folder: {dialog.FolderName}");
        }
    }

    private void BrowseLauncherFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Launcher Release Package (.zip or .exe)",
            Filter = "Release Packages (*.zip;*.exe)|*.zip;*.exe|All Files (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            LauncherPathTextBox.Text = dialog.FileName;
            AppendLog($"Selected launcher asset: {dialog.FileName}");
        }
    }

    private void ClearLauncher_Click(object sender, RoutedEventArgs e)
    {
        LauncherPathTextBox.Clear();
    }

    private void BrowseModFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Game / Mod Patch Folder"
        };
        if (dialog.ShowDialog(this) == true)
        {
            ModFolderTextBox.Text = dialog.FolderName;
            AppendLog($"Selected Game/Mod patch folder: {dialog.FolderName}");
        }
    }

    private void ClearModFolder_Click(object sender, RoutedEventArgs e)
    {
        ModFolderTextBox.Clear();
    }

    private void BrowsePreviousManifest_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Previous Baseline mod-update-manifest.json",
            Filter = "Manifest JSON (*.json)|*.json|All Files (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            PreviousManifestPathTextBox.Text = dialog.FileName;
            AppendLog($"Selected previous baseline manifest for delta-only patch: {dialog.FileName}");
        }
    }

    private void ClearPreviousManifest_Click(object sender, RoutedEventArgs e)
    {
        PreviousManifestPathTextBox.Clear();
    }

    private void AddExtraAssets_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Additional Release Assets (.zip)",
            Filter = "ZIP Archives (*.zip)|*.zip|All Files (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            foreach (var file in dialog.FileNames)
            {
                if (!_extraAssetPaths.Contains(file, StringComparer.OrdinalIgnoreCase))
                {
                    _extraAssetPaths.Add(file);
                }
            }

            UpdateExtraAssetsSummary();
            AppendLog($"Added {dialog.FileNames.Length} extra asset(s). Total extra assets: {_extraAssetPaths.Count}.");
        }
    }

    private void ClearExtraAssets_Click(object sender, RoutedEventArgs e)
    {
        _extraAssetPaths.Clear();
        UpdateExtraAssetsSummary();
    }

    private void UpdateExtraAssetsSummary()
    {
        ExtraAssetsSummaryTextBox.Text = _extraAssetPaths.Count == 0
            ? "(none)"
            : string.Join("; ", _extraAssetPaths.Select(Path.GetFileName));
    }

    private void BrowseStagingDir_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Local Staging Output Folder"
        };
        if (dialog.ShowDialog(this) == true)
        {
            _stagingDirManuallyEdited = true;
            StagingDirTextBox.Text = dialog.FolderName;
        }
    }

    private void OpenStagingDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = StagingDirTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir))
        {
            return;
        }

        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo
        {
            FileName = dir,
            UseShellExecute = true
        });
    }

    private void BrowsePrivateKey_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Local Ed25519 Private Key JSON (AdminKeyFile)",
            Filter = "JSON Key Files (*.json)|*.json|All Files (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            PrivateKeyPathTextBox.Text = dialog.FileName;
            AppendLog($"Selected Ed25519 key file (loaded only during signing): {Path.GetFileName(dialog.FileName)}");
        }
    }

    private void SavePatCredMgr_Click(object sender, RoutedEventArgs e)
    {
        var pat = GitHubPatBox.Password;
        if (string.IsNullOrWhiteSpace(pat))
        {
            MessageBox.Show(this, "Enter a GitHub PAT first.", "GitHub PAT", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var saved = GitHubCredentialStore.SavePat(pat);
            PatStatusText.Text = saved
                ? "PAT: Saved in Windows Credential Manager"
                : "PAT: Credential Manager write returned false";
            AppendLog(saved
                ? "Saved GitHub PAT securely to Windows Credential Manager."
                : "Failed to save GitHub PAT to Windows Credential Manager.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Credential Manager Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LoadPatCredMgr_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var pat = GitHubCredentialStore.LoadPat();
            if (string.IsNullOrWhiteSpace(pat))
            {
                PatStatusText.Text = "PAT: Not found in Windows Credential Manager";
                AppendLog("No saved GitHub PAT found in Windows Credential Manager.");
                return;
            }

            GitHubPatBox.Password = pat;
            PatStatusText.Text = "PAT: Loaded from Windows Credential Manager";
            AppendLog("Loaded GitHub PAT from Windows Credential Manager into memory.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Credential Manager Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearPat_Click(object sender, RoutedEventArgs e)
    {
        GitHubPatBox.Clear();
        try
        {
            GitHubCredentialStore.ClearPat();
        }
        catch
        {
            // Ignore if none stored
        }
        PatStatusText.Text = "PAT: Cleared (in-memory & CredMgr)";
        AppendLog("Cleared GitHub PAT from memory and Windows Credential Manager.");
    }

    private ReleasePublishInput BuildCurrentInput() => new()
    {
        Repository = RepoTextBox.Text.Trim(),
        TagName = VersionTagTextBox.Text.Trim(),
        ReleaseTitle = ReleaseTitleTextBox.Text.Trim(),
        ReleaseNotes = ReleaseNotesTextBox.Text,
        ModId = ModIdTextBox.Text.Trim(),
        LauncherInputPath = string.IsNullOrWhiteSpace(LauncherPathTextBox.Text) ? null : LauncherPathTextBox.Text.Trim(),
        ModPatchFolderPath = string.IsNullOrWhiteSpace(ModFolderTextBox.Text) ? null : ModFolderTextBox.Text.Trim(),
        ExtraAssetPaths = _extraAssetPaths.ToList(),
        StagingDirectory = StagingDirTextBox.Text.Trim(),
        IsDraft = DraftCheckBox.IsChecked == true,
        IsPreRelease = PreReleaseCheckBox.IsChecked == true,
        ForcePackageModAsZip = ForceModZipCheckBox.IsChecked == true,
        PreviousManifestPath = string.IsNullOrWhiteSpace(PreviousManifestPathTextBox.Text) ? null : PreviousManifestPathTextBox.Text.Trim(),
        IsBaseGameRelease = BaseGameReleaseCheckBox.IsChecked == true
    };

    private async void GenerateButton_Click(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Step 1: Generate SHA-256 & Delta Manifest", async (progress, ct) =>
        {
            var input = BuildCurrentInput();
            var result = await _publisherService.GenerateManifestAndHashesAsync(input, progress, ct);
            StagingDirTextBox.Text = result.StagingDirectory;
            SetBadge(Step1Badge, Step1BadgeText, $"1. HASH/MANIFEST: OK ({result.Assets.Count})", true);
            SetBadge(Step2Badge, Step2BadgeText, "2. ED25519 SIG: NEEDS SIGNING", null);
            AppendLog($"[Step 1 OK] {result.Message}");
            if (result.SkippedPerPcCount > 0)
            {
                AppendLog($"  Auto-excluded {result.SkippedPerPcCount} per-PC/runtime file(s) (Config.ini, logs, caches, UserData, etc.).");
            }
            AppendLog($"  Manifest: {result.ManifestPath}");
            AppendLog($"  Hashes:   {result.ReleaseHashesPath}");
            AppendLog($"  Checksums:{result.ChecksumsPath}");
        },
        onError: msg =>
        {
            SetBadge(Step1Badge, Step1BadgeText, "1. HASH/MANIFEST: BLOCKED/ERR", false);
            AppendLog($"[Step 1 ERROR] {msg}");
        });
    }

    private async void SignButton_Click(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Step 2: Sign Manifest with Ed25519 (+ Verify)", async (_, ct) =>
        {
            var stagingDir = StagingDirTextBox.Text.Trim();
            var keyPath = PrivateKeyPathTextBox.Text.Trim();
            var result = await _publisherService.SignManifestAndArtifactsAsync(stagingDir, keyPath, ct);

            SetBadge(Step2Badge, Step2BadgeText, $"2. ED25519 SIG: VERIFIED ({result.KeyId})", true);
            AppendLog($"[Step 2 OK] {result.Message}");
            AppendLog($"  PublicKeyBase64: {result.PublicKeyBase64}");
            foreach (var signed in result.SignedArtifacts)
            {
                AppendLog($"  Signed & Verified: {signed.ArtifactName} -> {signed.SignatureFileName}");
            }
        },
        onError: msg =>
        {
            SetBadge(Step2Badge, Step2BadgeText, "2. ED25519 SIG: FAILED", false);
            AppendLog($"[Step 2 ERROR] {msg}");
        });
    }

    private async void PublishButton_Click(object sender, RoutedEventArgs e)
    {
        var input = BuildCurrentInput();
        var pat = GitHubPatBox.Password;

        await RunOperationAsync("Step 3: Publish / Upload to GitHub Releases", async (progress, ct) =>
        {
            var result = await _publisherService.PublishToGitHubAsync(input, pat, progress, ct);
            SetBadge(Step3Badge, Step3BadgeText, result.IsDraft ? "3. GITHUB: DRAFT UPLOADED" : "3. GITHUB: PUBLISHED", true);
            AppendLog($"[Step 3 OK] {result.Message}");
            foreach (var asset in result.UploadedAssets)
            {
                AppendLog($"  Uploaded: {asset}");
            }
        },
        onError: msg =>
        {
            SetBadge(Step3Badge, Step3BadgeText, "3. GITHUB: FAILED", false);
            AppendLog($"[Step 3 ERROR] {msg}");
        });
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _operationCts?.Cancel();
        AppendLog("Cancellation requested...");
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        LogConsoleTextBox.Clear();
    }

    private async Task RunOperationAsync(
        string title,
        Func<IProgress<PublishProgress>, CancellationToken, Task> action,
        Action<string> onError)
    {
        if (_isBusy)
        {
            return;
        }

        _isBusy = true;
        SetBusyState(true);
        _operationCts = new CancellationTokenSource();
        UploadProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        ProgressStatusText.Text = title + "...";
        AppendLog($"--- {title} ---");

        var progress = new Progress<PublishProgress>(p =>
        {
            UploadProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
            ProgressPercentText.Text = $"{p.Percent:F1}%";
            ProgressStatusText.Text = p.Message;
        });

        try
        {
            await action(progress, _operationCts.Token);
            UploadProgressBar.Value = 100;
            ProgressPercentText.Text = "100%";
            ProgressStatusText.Text = title + " completed.";
        }
        catch (OperationCanceledException)
        {
            ProgressStatusText.Text = title + " cancelled.";
            AppendLog($"[CANCELLED] {title}");
        }
        catch (Exception ex)
        {
            ProgressStatusText.Text = "Error: " + ex.Message;
            onError(ex.Message);
            MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _operationCts.Dispose();
            _operationCts = null;
            _isBusy = false;
            SetBusyState(false);
        }
    }

    private void SetBusyState(bool busy)
    {
        GenerateButton.IsEnabled = !busy;
        SignButton.IsEnabled = !busy;
        PublishButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
    }

    private void SetBadge(System.Windows.Controls.Border border, System.Windows.Controls.TextBlock text, string label, bool? ok)
    {
        text.Text = label;
        if (ok == true)
        {
            border.Background = (Brush)FindResource("StatusVerifiedBrush");
            border.BorderBrush = (Brush)FindResource("StatusVerifiedBrush");
            text.Foreground = Brushes.White;
        }
        else if (ok == false)
        {
            border.Background = (Brush)FindResource("StatusMismatchBrush");
            border.BorderBrush = (Brush)FindResource("StatusMismatchBrush");
            text.Foreground = Brushes.White;
        }
        else
        {
            border.Background = (Brush)FindResource("BgElevatedBrush");
            border.BorderBrush = (Brush)FindResource("BorderBrush");
            text.Foreground = (Brush)FindResource("TextSecondaryBrush");
        }
    }

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        LogConsoleTextBox.AppendText(line);
        LogConsoleTextBox.ScrollToEnd();
    }
}
