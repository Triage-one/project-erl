using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Updating;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class UpdaterTests : IDisposable
{
    private readonly string _tempRoot;

    public UpdaterTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "Rf1UpdaterTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    [Theory]
    [InlineData("v3.1.0", "v3.0.0", true)]
    [InlineData("3.0.1", "v3.0.0", true)]
    [InlineData("v3.0.0", "2.1.0.2", true)]
    [InlineData("3.0.0", "2.1.0.2", true)]
    [InlineData("2.1.0.3", "2.1.0.2", true)]
    [InlineData("v3.0.0", "3.0.0", false)]
    [InlineData("v3.0.0", "3.0.0.0", false)]
    [InlineData("v3.0.0+build.42", "3.0.0", false)]
    [InlineData("v3.1.0", "3.1.0-beta.1", true)]
    [InlineData("v3.1.0-beta.1", "3.1.0", false)]
    [InlineData("3.1.0-beta.2", "3.1.0-beta.1", true)]
    [InlineData("3.1.0-beta.1", "3.1.0-alpha.9", true)]
    [InlineData("3.1.0-1", "3.1.0-alpha", false)]
    [InlineData("not-a-version", "3.0.0", false)]
    public void SemanticVersionComparer_HandlesTagsPrereleasesAndMetadata(
        string candidate,
        string current,
        bool expectedIsNewer)
    {
        Assert.Equal(expectedIsNewer, SemanticVersionComparer.IsNewerVersion(candidate, current));
    }

    [Fact]
    public async Task LauncherUpdateCheck_DetectsNewRelease_AndSendsGitHubHeaders()
    {
        HttpRequestHeaders? capturedHeaders = null;
        string? capturedUri = null;

        var handler = new StubHttpMessageHandler(req =>
        {
            capturedHeaders = req.Headers;
            capturedUri = req.RequestUri?.ToString();

            var payload = """
            {
              "tag_name": "v3.2.0",
              "name": "v3.2.0 League Update",
              "body": "Added auto-updater and delta patcher.",
              "html_url": "https://github.com/test-org/rf1-launcher/releases/tag/v3.2.0",
              "published_at": "2026-12-25T18:00:00Z",
              "assets": [
                {
                  "name": "Rf1Launcher-win-x64.zip",
                  "size": 1024,
                  "browser_download_url": "https://github.com/test-org/rf1-launcher/releases/download/v3.2.0/Rf1Launcher-win-x64.zip",
                  "digest": "sha256:0000000000000000000000000000000000000000000000000000000000000000"
                }
              ]
            }
            """;

            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            resp.Headers.Add("X-RateLimit-Remaining", "58");
            return resp;
        });

        using var client = new GitHubReleaseClient(handler);
        var service = new LauncherUpdateService(client, Path.Combine(_tempRoot, "launcher-temp"));

        var updateResult = await service.CheckForUpdateAsync("test-org", "rf1-launcher", "v3.0.0");

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, updateResult.Status);
        Assert.Equal("v3.0.0", updateResult.LocalVersion);
        Assert.Equal("v3.2.0", updateResult.LatestVersion);
        Assert.NotNull(updateResult.Release);
        Assert.Single(updateResult.Release!.Assets);
        Assert.Equal("https://api.github.com/repos/test-org/rf1-launcher/releases/latest", capturedUri);
        Assert.NotNull(capturedHeaders);
        Assert.Contains(capturedHeaders!.UserAgent, ua => ua.Product?.Name == "Rf1Launcher");
        Assert.Contains(capturedHeaders.Accept, a => a.MediaType == GitHubReleaseClient.GitHubAcceptHeader);

        // Same version should report UpToDate
        var upToDateResult = await service.CheckForUpdateAsync("test-org", "rf1-launcher", "v3.2.0");
        Assert.Equal(UpdateCheckStatus.UpToDate, upToDateResult.Status);
    }

    [Fact]
    public async Task ReleaseClient_OfflineNetworkException_ReturnsOfflineWithoutCrashing()
    {
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("No such host is known."));
        using var client = new GitHubReleaseClient(handler);
        var service = new LauncherUpdateService(client);

        var result = await service.CheckForUpdateAsync("test-org", "rf1-launcher", "v3.0.0");

        Assert.Equal(UpdateCheckStatus.Offline, result.Status);
        Assert.Null(result.Release);
    }

    [Fact]
    public async Task ReleaseClient_TimeoutTaskCanceledException_ReturnsOfflineWithoutCrashing()
    {
        var handler = new StubHttpMessageHandler(_ => throw new TaskCanceledException("Request timed out."));
        using var client = new GitHubReleaseClient(handler);
        var service = new LauncherUpdateService(client);

        var result = await service.CheckForUpdateAsync("test-org", "rf1-launcher", "v3.0.0");

        Assert.Equal(UpdateCheckStatus.Offline, result.Status);
        Assert.Null(result.Release);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "0")]
    [InlineData(HttpStatusCode.Forbidden, null)]
    [InlineData((HttpStatusCode)429, "0")]
    public async Task ReleaseClient_RateLimited403Or429_ReturnsRateLimitedWithResetTimestamp(
        HttpStatusCode statusCode,
        string? remainingHeader)
    {
        var expectedResetEpoch = 1798228800L; // 2026-12-25 20:00:00 UTC
        var handler = new StubHttpMessageHandler(_ =>
        {
            var resp = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent("{\"message\":\"API rate limit exceeded\"}", Encoding.UTF8, "application/json")
            };
            if (remainingHeader is not null)
            {
                resp.Headers.Add("X-RateLimit-Remaining", remainingHeader);
            }
            resp.Headers.Add("X-RateLimit-Reset", expectedResetEpoch.ToString());
            return resp;
        });

        using var client = new GitHubReleaseClient(handler);
        var result = await client.GetLatestReleaseAsync("test-org", "rf1-launcher");

        Assert.Equal(UpdateCheckStatus.RateLimited, result.Status);
        Assert.NotNull(result.Release);
        Assert.Equal(0, result.Release!.RateLimitRemaining);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(expectedResetEpoch), result.Release.RateLimitResetUtc);
    }

    [Fact]
    public async Task ReleaseClient_Http404AndMalformedJson_ReturnErrorWithoutCrashing()
    {
        var notFoundHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using (var client = new GitHubReleaseClient(notFoundHandler))
        {
            var res = await client.GetLatestReleaseAsync("test-org", "missing-repo");
            Assert.Equal(UpdateCheckStatus.Error, res.Status);
        }

        var badJsonHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{ invalid json", Encoding.UTF8, "application/json")
        });
        using (var client = new GitHubReleaseClient(badJsonHandler))
        {
            var res = await client.GetLatestReleaseAsync("test-org", "bad-json");
            Assert.Equal(UpdateCheckStatus.Error, res.Status);
        }
    }

    [Fact]
    public async Task LauncherDownload_VerifiesSha256_AndDeletesCorruptDownloadOnMismatch()
    {
        var validPayload = Encoding.UTF8.GetBytes("mock-zip-archive-contents-for-v3.2.0");
        var validSha = Convert.ToHexString(SHA256.HashData(validPayload)).ToLowerInvariant();
        var corruptPayload = Encoding.UTF8.GetBytes("tampered-corrupt-bytes");

        var serveCorrupt = false;
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(serveCorrupt ? corruptPayload : validPayload)
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var tempUpdateRoot = Path.Combine(_tempRoot, "launcher-stage");
        var appDir = Path.Combine(_tempRoot, "app");
        Directory.CreateDirectory(appDir);
        var exePath = Path.Combine(appDir, "Rf1Launcher.UI.exe");

        var release = new GitHubReleaseInfo(
            TagName: "v3.2.0",
            Version: "3.2.0",
            Name: "v3.2.0",
            Body: "Notes",
            HtmlUrl: "https://github.com/test-org/rf1-launcher/releases/tag/v3.2.0",
            PublishedAt: DateTimeOffset.UtcNow,
            Assets:
            [
                new GitHubReleaseAsset(
                    "Rf1Launcher-win-x64.zip",
                    validPayload.Length,
                    "https://github.com/test-org/rf1-launcher/releases/download/v3.2.0/Rf1Launcher-win-x64.zip",
                    Digest: $"sha256:{validSha}")
            ]);

        using var client = new GitHubReleaseClient(handler);
        var service = new LauncherUpdateService(client, tempUpdateRoot);

        // 1. Valid SHA-256 succeeds and creates helper script
        var okStage = await service.DownloadAndStageUpdateAsync(release, appDir, exePath);
        Assert.True(okStage.Success);
        Assert.NotNull(okStage.Plan);
        Assert.Equal(validSha, okStage.ActualSha256);
        Assert.True(File.Exists(okStage.Plan!.DownloadedFilePath));
        Assert.True(File.Exists(okStage.Plan.HelperScriptPath));

        // 2. Corrupt payload fails SHA-256 and deletes corrupt temp file
        File.Delete(okStage.Plan.DownloadedFilePath);
        serveCorrupt = true;
        var failStage = await service.DownloadAndStageUpdateAsync(release, appDir, exePath);
        Assert.False(failStage.Success);
        Assert.Null(failStage.Plan);
        Assert.False(File.Exists(okStage.Plan.DownloadedFilePath));
    }

    [Fact]
    public async Task LauncherDownload_VerifiesOptionalEd25519SignatureAsset()
    {
        var payload = Encoding.UTF8.GetBytes("signed-launcher-package-bytes");
        var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var validSigBase64 = Ed25519CryptoService.SignToBase64(payload, keyPair.PrivateSeed);

        var sigToServe = validSigBase64;
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                };
            }
            if (url.EndsWith(".sig", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sigToServe, Encoding.UTF8, "text/plain")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var release = new GitHubReleaseInfo(
            TagName: "v3.3.0",
            Version: "3.3.0",
            Name: "v3.3.0",
            Body: "Signed",
            HtmlUrl: "https://github.com/test-org/rf1-launcher/releases/tag/v3.3.0",
            PublishedAt: DateTimeOffset.UtcNow,
            Assets:
            [
                new GitHubReleaseAsset(
                    "Rf1Launcher-win-x64.zip",
                    payload.Length,
                    "https://github.com/test-org/rf1-launcher/releases/download/v3.3.0/Rf1Launcher-win-x64.zip",
                    Digest: $"sha256:{sha}"),
                new GitHubReleaseAsset(
                    "Rf1Launcher-win-x64.zip.sig",
                    validSigBase64.Length,
                    "https://github.com/test-org/rf1-launcher/releases/download/v3.3.0/Rf1Launcher-win-x64.zip.sig")
            ]);

        var stageDir = Path.Combine(_tempRoot, "sig-stage");
        var appDir = Path.Combine(_tempRoot, "app-sig");
        Directory.CreateDirectory(appDir);

        using var client = new GitHubReleaseClient(handler);
        var service = new LauncherUpdateService(client, stageDir);

        var ok = await service.DownloadAndStageUpdateAsync(
            release,
            appDir,
            Path.Combine(appDir, "Rf1Launcher.UI.exe"),
            trustedPublicKey: keyPair.PublicKey);
        Assert.True(ok.Success);
        Assert.True(ok.SignatureVerified);

        // Invalid signature must fail and remove staged file
        sigToServe = Convert.ToBase64String(new byte[64]);
        var bad = await service.DownloadAndStageUpdateAsync(
            release,
            appDir,
            Path.Combine(appDir, "Rf1Launcher.UI.exe"),
            trustedPublicKey: keyPair.PublicKey);
        Assert.False(bad.Success);
        Assert.False(bad.SignatureVerified);
        Assert.False(File.Exists(ok.Plan!.DownloadedFilePath));
    }

    [Fact]
    public void PrepareHelperScript_GeneratesPidWaitSwapRelaunchAndProtectsLauncherData()
    {
        using var client = new GitHubReleaseClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var tempRoot = Path.Combine(_tempRoot, "helper-test");
        var service = new LauncherUpdateService(client, tempRoot);

        var versionDir = Path.Combine(tempRoot, "3.2.0");
        var appDir = Path.Combine(_tempRoot, "LauncherApp");
        var plan = new UpdateApplyPlan(
            TargetVersion: "v3.2.0",
            DownloadUrl: "https://github.com/test/repo/releases/download/v3.2.0/Rf1Launcher.zip",
            AssetName: "Rf1Launcher.zip",
            TempDir: versionDir,
            DownloadedFilePath: Path.Combine(versionDir, "Rf1Launcher.zip"),
            HelperScriptPath: Path.Combine(versionDir, "apply-launcher-update.bat"),
            AppDir: appDir,
            TargetExecutablePath: Path.Combine(appDir, "Rf1Launcher.UI.exe"),
            CurrentProcessId: 42424,
            BackupDir: Path.Combine(versionDir, "backup"),
            IsZipArchive: true);

        var scriptPath = service.PrepareHelperScript(plan);
        Assert.True(File.Exists(scriptPath));

        var content = File.ReadAllText(scriptPath);
        Assert.Contains("42424", content);
        Assert.Contains("tasklist /FI \"PID eq %TARGET_PID%\"", content);
        Assert.Contains("Expand-Archive", content);
        Assert.Contains("/XD LauncherData UserData SavedLogs", content);
        Assert.Contains("start \"\" \"%TARGET_EXE%\"", content);
        Assert.Contains("BACKUP_EXE", content);
    }

    [Fact]
    public async Task ModDeltaDiff_SelectsOnlyChangedAndMissingFiles_SkippingUnchanged()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactor");
        Directory.CreateDirectory(Path.Combine(gameDir, "GameData", "Locations"));
        Directory.CreateDirectory(Path.Combine(gameDir, "GameData", "Vehicles"));

        var unchangedBytes = Encoding.UTF8.GetBytes("multi-gb-track-mas-unchanged-content");
        var unchangedPath = Path.Combine(gameDir, "GameData", "Locations", "Monza.mas");
        await File.WriteAllBytesAsync(unchangedPath, unchangedBytes);
        var unchangedSha = Convert.ToHexString(SHA256.HashData(unchangedBytes)).ToLowerInvariant();

        var modifiedLocalPath = Path.Combine(gameDir, "GameData", "Vehicles", "car_skin.dds");
        await File.WriteAllBytesAsync(modifiedLocalPath, Encoding.UTF8.GetBytes("old-skin-bytes"));

        var newModifiedBytes = Encoding.UTF8.GetBytes("new-updated-skin-bytes-v3.1");
        var modifiedSha = Convert.ToHexString(SHA256.HashData(newModifiedBytes)).ToLowerInvariant();

        var missingBytes = Encoding.UTF8.GetBytes("new-track-patch-bytes");
        var missingSha = Convert.ToHexString(SHA256.HashData(missingBytes)).ToLowerInvariant();

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_1999_2002",
            Version = "3.1.0",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = "GameData/Locations/Monza.mas",
                    Sha256 = unchangedSha,
                    Size = unchangedBytes.Length,
                    AssetName = "Monza.mas"
                },
                new ModDeltaFileEntry
                {
                    RelativePath = "GameData/Vehicles/car_skin.dds",
                    Sha256 = modifiedSha,
                    Size = newModifiedBytes.Length,
                    AssetName = "car_skin.dds"
                },
                new ModDeltaFileEntry
                {
                    RelativePath = "GameData/Locations/Spa_patch.gdb",
                    Sha256 = missingSha,
                    Size = missingBytes.Length,
                    AssetName = "Spa_patch.gdb"
                }
            ]
        };

        var diff = await ModDeltaManifestHelper.ComputeLocalDiffAsync(manifest, gameDir);

        Assert.Equal(1, diff.SkippedUnchangedCount);
        Assert.Equal(2, diff.ChangedFiles.Count);
        Assert.DoesNotContain(diff.ChangedFiles, f => f.RelativePath == "GameData/Locations/Monza.mas");
        Assert.Contains(diff.ChangedFiles, f => f.RelativePath == "GameData/Vehicles/car_skin.dds");
        Assert.Contains(diff.ChangedFiles, f => f.RelativePath == "GameData/Locations/Spa_patch.gdb");
    }

    [Fact]
    public async Task ModDeltaUpdate_DownloadsOnlyChangedFiles_RetriesTransient500_AndVerifiesSha256()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorDelta");
        Directory.CreateDirectory(Path.Combine(gameDir, "GameData", "Tracks"));
        Directory.CreateDirectory(Path.Combine(gameDir, "UserData", "Player"));

        var unchangedBytes = Encoding.UTF8.GetBytes("already-valid-huge-file");
        var unchangedSha = Convert.ToHexString(SHA256.HashData(unchangedBytes)).ToLowerInvariant();
        await File.WriteAllBytesAsync(Path.Combine(gameDir, "GameData", "Tracks", "BigTrack.mas"), unchangedBytes);

        var updatedBytes = Encoding.UTF8.GetBytes("updated-mod-config-v3.1");
        var updatedSha = Convert.ToHexString(SHA256.HashData(updatedBytes)).ToLowerInvariant();

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_1999_2002",
            Version = "3.1.0",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = "GameData/Tracks/BigTrack.mas",
                    Sha256 = unchangedSha,
                    Size = unchangedBytes.Length,
                    AssetName = "BigTrack.mas"
                },
                new ModDeltaFileEntry
                {
                    RelativePath = "rFm/F1_2002.rfm",
                    Sha256 = updatedSha,
                    Size = updatedBytes.Length,
                    AssetName = "F1_2002.rfm"
                }
            ]
        };

        var manifestJson = JsonSerializer.Serialize(manifest);
        var releaseJson = """
        {
          "tag_name": "v3.1.0",
          "name": "Mod v3.1.0",
          "body": "Patch",
          "html_url": "https://github.com/test-org/rf1-mod/releases/tag/v3.1.0",
          "assets": [
            {
              "name": "mod-update-manifest.json",
              "size": 500,
              "browser_download_url": "https://github.com/test-org/rf1-mod/releases/download/v3.1.0/mod-update-manifest.json"
            },
            {
              "name": "F1_2002.rfm",
              "size": 22,
              "browser_download_url": "https://github.com/test-org/rf1-mod/releases/download/v3.1.0/F1_2002.rfm"
            },
            {
              "name": "BigTrack.mas",
              "size": 23,
              "browser_download_url": "https://github.com/test-org/rf1-mod/releases/download/v3.1.0/BigTrack.mas"
            }
          ]
        }
        """;

        var rfmAttempts = 0;
        var bigTrackDownloadCount = 0;

        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
                };
            }
            if (url.EndsWith("/mod-update-manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, Encoding.UTF8, "application/json")
                };
            }
            if (url.EndsWith("/F1_2002.rfm", StringComparison.OrdinalIgnoreCase))
            {
                rfmAttempts++;
                if (rfmAttempts == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(updatedBytes)
                };
            }
            if (url.EndsWith("/BigTrack.mas", StringComparison.OrdinalIgnoreCase))
            {
                bigTrackDownloadCount++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(unchangedBytes)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new GitHubReleaseClient(handler);
        var modService = new ModDeltaUpdateService(client);

        var check = await modService.CheckForModDeltaAsync("test-org", "rf1-mod", gameDir, "v3.0.0");
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, check.Status);
        Assert.Single(check.ChangedFiles);
        Assert.Equal(1, check.SkippedUnchangedCount);

        var progressReports = new List<UpdateProgress>();
        var syncProgress = new Progress<UpdateProgress>(p => progressReports.Add(p));

        var apply = await modService.ApplyDeltaUpdateAsync(
            check,
            gameDir,
            syncProgress,
            maxRetries: 2,
            initialBackoff: TimeSpan.FromMilliseconds(5));

        Assert.True(apply.Success);
        Assert.Equal(1, apply.FilesUpdated);
        Assert.Equal(1, apply.FilesSkipped);
        Assert.Equal(2, rfmAttempts); // 1 transient 500 + 1 retry success
        Assert.Equal(0, bigTrackDownloadCount); // NEVER redownloaded unchanged file!
        Assert.Equal(updatedBytes, await File.ReadAllBytesAsync(Path.Combine(gameDir, "rFm", "F1_2002.rfm")));
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("GameData/../../evil.dll")]
    [InlineData("C:/Windows/System32/evil.dll")]
    [InlineData("/etc/passwd")]
    [InlineData("UserData/Player/Player.PLR")]
    [InlineData("SavedLogs/2026-12-25_Race.xml")]
    [InlineData("LauncherData/settings.json")]
    [InlineData("GameData/CON.txt")]
    public async Task ModDeltaUpdate_RejectsPathTraversalAndProtectedDirectories(string unsafePath)
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorUnsafe");
        Directory.CreateDirectory(gameDir);

        var dummyBytes = Encoding.UTF8.GetBytes("evil");
        var dummySha = Convert.ToHexString(SHA256.HashData(dummyBytes)).ToLowerInvariant();

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_1999_2002",
            Version = "3.1.0",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = unsafePath,
                    Sha256 = dummySha,
                    Size = dummyBytes.Length,
                    DownloadUrl = "https://github.com/test-org/rf1-mod/releases/download/v3.1.0/evil.dll"
                }
            ]
        };

        var release = new GitHubReleaseInfo(
            TagName: "v3.1.0",
            Version: "3.1.0",
            Name: "Mod v3.1.0",
            Body: "Unsafe",
            HtmlUrl: "https://github.com/test-org/rf1-mod/releases/tag/v3.1.0",
            PublishedAt: DateTimeOffset.UtcNow,
            Assets: Array.Empty<GitHubReleaseAsset>());

        var downloadAttempted = false;
        using var client = new GitHubReleaseClient(new StubHttpMessageHandler(_ =>
        {
            downloadAttempted = true;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(dummyBytes)
            };
        }));

        var service = new ModDeltaUpdateService(client);
        var result = await service.ApplyDeltaUpdateAsync(
            release,
            manifest,
            gameDir,
            skipPerPcProtectedEntries: false);

        Assert.False(result.Success);
        Assert.False(downloadAttempted);
        Assert.Throws<InvalidDataException>(() => UpdatePathGuard.ValidateAndResolveSafePath(gameDir, unsafePath));
    }

    [Fact]
    public async Task ModDeltaUpdate_RejectsSha256Mismatch_AndPreservesExistingLocalFile()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorShaFail");
        var targetDir = Path.Combine(gameDir, "rFm");
        Directory.CreateDirectory(targetDir);
        var localPath = Path.Combine(targetDir, "F1_2002.rfm");
        var originalContent = Encoding.UTF8.GetBytes("original-valid-rfm");
        await File.WriteAllBytesAsync(localPath, originalContent);

        var expectedSha = new string('f', 64);
        var badDownloadedBytes = Encoding.UTF8.GetBytes("corrupt-stream-bytes");

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_1999_2002",
            Version = "3.1.0",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = "rFm/F1_2002.rfm",
                    Sha256 = expectedSha,
                    Size = badDownloadedBytes.Length,
                    DownloadUrl = "https://github.com/test-org/rf1-mod/releases/download/v3.1.0/F1_2002.rfm"
                }
            ]
        };

        var release = new GitHubReleaseInfo(
            TagName: "v3.1.0",
            Version: "3.1.0",
            Name: "Mod v3.1.0",
            Body: "Test",
            HtmlUrl: "https://github.com/test-org/rf1-mod/releases/tag/v3.1.0",
            PublishedAt: DateTimeOffset.UtcNow,
            Assets: Array.Empty<GitHubReleaseAsset>());

        using var client = new GitHubReleaseClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(badDownloadedBytes)
            }));

        var service = new ModDeltaUpdateService(client);
        var result = await service.ApplyDeltaUpdateAsync(release, manifest, gameDir, maxRetries: 0);

        Assert.False(result.Success);
        Assert.Contains("SHA-256 mismatch", result.Message);
        Assert.Equal(originalContent, await File.ReadAllBytesAsync(localPath));
    }

    [Fact]
    public async Task DryRunMode_SimulatesBothLauncherAndModChecksWithoutNetwork()
    {
        var networkCalled = false;
        using var client = new GitHubReleaseClient(
            new StubHttpMessageHandler(_ =>
            {
                networkCalled = true;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }),
            isDryRun: true);

        var launcherSvc = new LauncherUpdateService(client, Path.Combine(_tempRoot, "dry-launcher"));
        var modSvc = new ModDeltaUpdateService(client);

        var launcherCheck = await launcherSvc.CheckForUpdateAsync("owner", "launcher-repo", "v3.0.0");
        var modCheck = await modSvc.CheckForModDeltaAsync("owner", "mod-repo", Path.Combine(_tempRoot, "dry-game"), "v3.0.0");

        Assert.False(networkCalled);
        Assert.True(launcherCheck.IsDryRun);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, launcherCheck.Status);
        Assert.True(modCheck.IsDryRun);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, modCheck.Status);
        Assert.NotEmpty(modCheck.ChangedFiles);
    }

    [Fact]
    public async Task ReleaseClient_ETagCaching_SendsIfNoneMatch_AndHandles304NotModified()
    {
        var callCount = 0;
        string? secondIfNoneMatch = null;
        string? requestedUri = null;

        var handler = new StubHttpMessageHandler(req =>
        {
            callCount++;
            requestedUri = req.RequestUri?.ToString();

            if (callCount == 1)
            {
                var payload = """
                {
                  "tag_name": "v3.4.0",
                  "name": "v3.4.0",
                  "body": "ETag cached release",
                  "html_url": "https://github.com/Triage-one/project-erl/releases/tag/v3.4.0",
                  "assets": []
                }
                """;
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                resp.Headers.ETag = new EntityTagHeaderValue("\"etag-v340\"");
                resp.Headers.Add("X-RateLimit-Remaining", "59");
                return resp;
            }

            secondIfNoneMatch = req.Headers.IfNoneMatch.FirstOrDefault()?.Tag;
            var notModified = new HttpResponseMessage(HttpStatusCode.NotModified);
            notModified.Headers.Add("X-RateLimit-Remaining", "59");
            return notModified;
        });

        using var client = new GitHubReleaseClient(handler);

        var first = await client.GetLatestReleaseAsync("Triage-one", "project-erl");
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, first.Status);
        Assert.False(first.IsNotModifiedCacheHit);
        Assert.Equal("v3.4.0", first.Release?.TagName);
        Assert.Equal("https://api.github.com/repos/Triage-one/project-erl/releases/latest", requestedUri);

        var second = await client.GetLatestReleaseAsync("Triage-one", "project-erl");
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, second.Status);
        Assert.True(second.IsNotModifiedCacheHit);
        Assert.Equal("\"etag-v340\"", secondIfNoneMatch);
        Assert.Equal("v3.4.0", second.Release?.TagName);
    }

    [Fact]
    public async Task ModDeltaCheck_VerifiesEd25519ManifestSignature_AndRejectsTamperedManifest()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorSignedManifest");
        Directory.CreateDirectory(gameDir);

        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var fileBytes = Encoding.UTF8.GetBytes("signed-mod-file");
        var fileSha = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_Challenge_1999_2002_v3",
            Version = "3.4.0",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = "rFm/F1_Challenge.rfm",
                    Sha256 = fileSha,
                    Size = fileBytes.Length,
                    AssetName = "F1_Challenge.rfm"
                }
            ]
        };

        var manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest));
        var sigBase64 = Ed25519CryptoService.SignToBase64(manifestBytes, keyPair.PrivateSeed);

        var releaseJson = """
        {
          "tag_name": "v3.4.0",
          "name": "v3.4.0",
          "body": "Signed release",
          "html_url": "https://github.com/Triage-one/project-erl/releases/tag/v3.4.0",
          "assets": [
            {
              "name": "mod-update-manifest.json",
              "size": 300,
              "browser_download_url": "https://github.com/Triage-one/project-erl/releases/download/v3.4.0/mod-update-manifest.json"
            },
            {
              "name": "mod-update-manifest.json.sig",
              "size": 88,
              "browser_download_url": "https://github.com/Triage-one/project-erl/releases/download/v3.4.0/mod-update-manifest.json.sig"
            }
          ]
        }
        """;

        var serveTampered = false;
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
                };
            }
            if (url.EndsWith("/mod-update-manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = serveTampered
                    ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifestBytes) + " ")
                    : manifestBytes;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes)
                };
            }
            if (url.EndsWith("/mod-update-manifest.json.sig", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sigBase64, Encoding.UTF8, "text/plain")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new GitHubReleaseClient(handler);
        var modService = new ModDeltaUpdateService(client);

        var okResult = await modService.CheckForModDeltaAsync(
            "Triage-one",
            "project-erl",
            gameDir,
            "v3.0.0",
            trustedPublicKey: keyPair.PublicKey);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, okResult.Status);
        Assert.True(okResult.SignatureVerified);
        Assert.Single(okResult.ChangedFiles);

        serveTampered = true;
        var tamperedResult = await modService.CheckForModDeltaAsync(
            "Triage-one",
            "project-erl",
            gameDir,
            "v3.0.0",
            trustedPublicKey: keyPair.PublicKey);

        Assert.Equal(UpdateCheckStatus.Error, tamperedResult.Status);
        Assert.False(tamperedResult.SignatureVerified);
        Assert.Contains("Ed25519 signature verification failed", tamperedResult.Message);
    }

    [Fact]
    public async Task ModDeltaDiff_SkipsPerPcFiles_ConfigIni_Logs_DxvkCache_WithoutOverwriting()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorPerPcSkip");
        Directory.CreateDirectory(Path.Combine(gameDir, "rFm"));
        Directory.CreateDirectory(Path.Combine(gameDir, "UserData", "Player"));

        var localConfig = Encoding.UTF8.GetBytes("ShaderLevel=2\r\n");
        await File.WriteAllBytesAsync(Path.Combine(gameDir, "Config.ini"), localConfig);

        var rfmBytes = Encoding.UTF8.GetBytes("rfm-content-v3");
        var rfmSha = Convert.ToHexString(SHA256.HashData(rfmBytes)).ToLowerInvariant();
        await File.WriteAllBytesAsync(Path.Combine(gameDir, "rFm", "F1_Challenge.rfm"), rfmBytes);

        var differentSha = new string('1', 64);
        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_Challenge_1999_2002_v3",
            Version = "3.0.0",
            Files =
            [
                new ModDeltaFileEntry { RelativePath = "Config.ini", Sha256 = differentSha, Size = 99 },
                new ModDeltaFileEntry { RelativePath = "F1CSpray.log", Sha256 = differentSha, Size = 50 },
                new ModDeltaFileEntry { RelativePath = "rFactor.dxvk-cache", Sha256 = differentSha, Size = 500 },
                new ModDeltaFileEntry { RelativePath = "UserData/Player/Player.PLR", Sha256 = differentSha, Size = 200 },
                new ModDeltaFileEntry { RelativePath = "rFm/F1_Challenge.rfm", Sha256 = rfmSha, Size = rfmBytes.Length }
            ]
        };

        var diff = await ModDeltaManifestHelper.ComputeLocalDiffAsync(
            manifest,
            gameDir,
            allowProtectedPaths: false,
            skipPerPcProtectedEntries: true);

        Assert.Empty(diff.ChangedFiles);
        Assert.Equal(5, diff.SkippedUnchangedCount);
        Assert.Equal(localConfig, await File.ReadAllBytesAsync(Path.Combine(gameDir, "Config.ini")));
    }

    [Fact]
    public async Task ModDeltaUpdate_ZipPackageFallback_DownloadsOnce_ExtractsOnlyChangedNonProtectedFiles_WithNestedPrefix()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorZipFallback");
        Directory.CreateDirectory(Path.Combine(gameDir, "GameData", "Locations"));

        var localConfig = Encoding.UTF8.GetBytes("USER_LOCAL_CONFIG_DO_NOT_TOUCH");
        await File.WriteAllBytesAsync(Path.Combine(gameDir, "Config.ini"), localConfig);

        var unchangedBytes = Encoding.UTF8.GetBytes("unchanged-monza-mas");
        var unchangedSha = Convert.ToHexString(SHA256.HashData(unchangedBytes)).ToLowerInvariant();
        await File.WriteAllBytesAsync(Path.Combine(gameDir, "GameData", "Locations", "Monza.mas"), unchangedBytes);

        var newCarBytes = Encoding.UTF8.GetBytes("new-car-veh-v3.1.0");
        var newCarSha = Convert.ToHexString(SHA256.HashData(newCarBytes)).ToLowerInvariant();

        // Build ModPatch-v3.1.0.zip with nested rFactor/ prefix
        var zipPath = Path.Combine(_tempRoot, "ModPatch-v3.1.0.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var cfgEntry = archive.CreateEntry("rFactor/Config.ini");
            await using (var s = cfgEntry.Open())
            {
                await s.WriteAsync(Encoding.UTF8.GetBytes("OVERWRITTEN_CONFIG_SHOULD_NEVER_APPLY"));
            }

            var monzaEntry = archive.CreateEntry("rFactor/GameData/Locations/Monza.mas");
            await using (var s = monzaEntry.Open())
            {
                await s.WriteAsync(unchangedBytes);
            }

            var carEntry = archive.CreateEntry("rFactor/GameData/Vehicles/new_car.veh");
            await using (var s = carEntry.Open())
            {
                await s.WriteAsync(newCarBytes);
            }
        }
        var zipBytes = await File.ReadAllBytesAsync(zipPath);

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_Challenge_1999_2002_v3",
            Version = "3.1.0",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = "Config.ini",
                    Sha256 = new string('2', 64),
                    Size = 10,
                    AssetName = "ModPatch-v3.1.0.zip"
                },
                new ModDeltaFileEntry
                {
                    RelativePath = "GameData/Locations/Monza.mas",
                    Sha256 = unchangedSha,
                    Size = unchangedBytes.Length,
                    AssetName = "ModPatch-v3.1.0.zip"
                },
                new ModDeltaFileEntry
                {
                    RelativePath = "GameData/Vehicles/new_car.veh",
                    Sha256 = newCarSha,
                    Size = newCarBytes.Length,
                    AssetName = "ModPatch-v3.1.0.zip"
                }
            ]
        };

        var manifestJson = JsonSerializer.Serialize(manifest);
        var releaseJson = $$"""
        {
          "tag_name": "v3.1.0",
          "name": "Mod v3.1.0",
          "body": "Patch zip",
          "html_url": "https://github.com/Triage-one/project-erl/releases/tag/v3.1.0",
          "assets": [
            {
              "name": "mod-update-manifest.json",
              "size": {{manifestJson.Length}},
              "browser_download_url": "https://github.com/Triage-one/project-erl/releases/download/v3.1.0/mod-update-manifest.json"
            },
            {
              "name": "ModPatch-v3.1.0.zip",
              "size": {{zipBytes.Length}},
              "browser_download_url": "https://github.com/Triage-one/project-erl/releases/download/v3.1.0/ModPatch-v3.1.0.zip"
            }
          ]
        }
        """;

        var zipDownloadCount = 0;
        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
                };
            }
            if (url.EndsWith("/mod-update-manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, Encoding.UTF8, "application/json")
                };
            }
            if (url.EndsWith("/ModPatch-v3.1.0.zip", StringComparison.OrdinalIgnoreCase))
            {
                zipDownloadCount++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new GitHubReleaseClient(handler);
        var modService = new ModDeltaUpdateService(client);

        var check = await modService.CheckForModDeltaAsync("Triage-one", "project-erl", gameDir, "v3.0.0");
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, check.Status);
        Assert.Single(check.ChangedFiles);
        Assert.Equal("GameData/Vehicles/new_car.veh", check.ChangedFiles[0].RelativePath);

        var apply = await modService.ApplyDeltaUpdateAsync(check, gameDir);
        Assert.True(apply.Success);
        Assert.Equal(1, zipDownloadCount);
        Assert.Equal(1, apply.FilesUpdated);
        Assert.Equal(newCarBytes, await File.ReadAllBytesAsync(Path.Combine(gameDir, "GameData", "Vehicles", "new_car.veh")));
        Assert.Equal(localConfig, await File.ReadAllBytesAsync(Path.Combine(gameDir, "Config.ini")));
    }

    [Fact]
    public async Task ModDeltaCheck_WhenLocalVersionMatchesTag_AndOnlyConfigIniDiffers_ReturnsUpToDate()
    {
        var gameDir = Path.Combine(_tempRoot, "rFactorSameTag");
        Directory.CreateDirectory(Path.Combine(gameDir, "rFm"));
        await File.WriteAllTextAsync(Path.Combine(gameDir, "Config.ini"), "LOCAL_CONFIG=1");

        var rfmBytes = Encoding.UTF8.GetBytes("rfm-v3.0.0");
        var rfmSha = Convert.ToHexString(SHA256.HashData(rfmBytes)).ToLowerInvariant();
        await File.WriteAllBytesAsync(Path.Combine(gameDir, "rFm", "F1_Challenge.rfm"), rfmBytes);

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_Challenge_1999_2002_v3",
            Version = "3.0.0",
            Files =
            [
                new ModDeltaFileEntry { RelativePath = "Config.ini", Sha256 = new string('9', 64), Size = 42 },
                new ModDeltaFileEntry { RelativePath = "rFm/F1_Challenge.rfm", Sha256 = rfmSha, Size = rfmBytes.Length }
            ]
        };

        var manifestJson = JsonSerializer.Serialize(manifest);
        var releaseJson = """
        {
          "tag_name": "v3.0.0",
          "name": "v3.0.0",
          "body": "Initial release",
          "html_url": "https://github.com/Triage-one/project-erl/releases/tag/v3.0.0",
          "assets": [
            {
              "name": "mod-update-manifest.json",
              "size": 250,
              "browser_download_url": "https://github.com/Triage-one/project-erl/releases/download/v3.0.0/mod-update-manifest.json"
            }
          ]
        }
        """;

        using var client = new GitHubReleaseClient(new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
                };
            }
            if (url.EndsWith("/mod-update-manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var modService = new ModDeltaUpdateService(client);
        var check = await modService.CheckForModDeltaAsync("Triage-one", "project-erl", gameDir, "v3.0.0");

        Assert.Equal(UpdateCheckStatus.UpToDate, check.Status);
        Assert.Empty(check.ChangedFiles);
    }

    [Fact]
    public async Task LauncherUpdateService_LiveReleaseFormat_VerifiesChecksumsTxtAndSigAsset()
    {
        var zipPayload = Encoding.UTF8.GetBytes("Rf1Launcher-v3.0.0-win-x64-binary-payload");
        var zipSha = Convert.ToHexString(SHA256.HashData(zipPayload)).ToLowerInvariant();
        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var sigBase64 = Ed25519CryptoService.SignToBase64(zipPayload, keyPair.PrivateSeed);
        var checksumsTxt = $"{zipSha}  Rf1Launcher-v3.0.0-win-x64.zip\n{new string('a', 64)}  mod-update-manifest.json\n";

        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("Rf1Launcher-v3.0.0-win-x64.zip", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipPayload) };
            }
            if (url.EndsWith("Rf1Launcher-v3.0.0-win-x64.zip.sig", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sigBase64, Encoding.UTF8, "text/plain") };
            }
            if (url.EndsWith("checksums.txt", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(checksumsTxt, Encoding.UTF8, "text/plain") };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var release = new GitHubReleaseInfo(
            TagName: "v3.0.0",
            Version: "3.0.0",
            Name: "v3.0.0",
            Body: "Live release layout",
            HtmlUrl: "https://github.com/Triage-one/project-erl/releases/tag/v3.0.0",
            PublishedAt: DateTimeOffset.UtcNow,
            Assets:
            [
                new GitHubReleaseAsset("rFChallenge99-02_Friends_v3.0.0.zip", 1_270_000_000, "https://github.com/Triage-one/project-erl/releases/download/v3.0.0/rFChallenge99-02_Friends_v3.0.0.zip"),
                new GitHubReleaseAsset("Rf1Launcher-v3.0.0-win-x64.zip", zipPayload.Length, "https://github.com/Triage-one/project-erl/releases/download/v3.0.0/Rf1Launcher-v3.0.0-win-x64.zip"),
                new GitHubReleaseAsset("Rf1Launcher-v3.0.0-win-x64.zip.sig", sigBase64.Length, "https://github.com/Triage-one/project-erl/releases/download/v3.0.0/Rf1Launcher-v3.0.0-win-x64.zip.sig"),
                new GitHubReleaseAsset("checksums.txt", checksumsTxt.Length, "https://github.com/Triage-one/project-erl/releases/download/v3.0.0/checksums.txt")
            ]);

        var stageDir = Path.Combine(_tempRoot, "live-launcher-stage");
        var appDir = Path.Combine(_tempRoot, "live-app");
        Directory.CreateDirectory(appDir);

        using var client = new GitHubReleaseClient(handler);
        var service = new LauncherUpdateService(client, stageDir);

        var stage = await service.DownloadAndStageUpdateAsync(
            release,
            appDir,
            Path.Combine(appDir, "Rf1Launcher.UI.exe"),
            trustedPublicKey: keyPair.PublicKey);

        Assert.True(stage.Success);
        Assert.True(stage.SignatureVerified);
        Assert.Equal(zipSha, stage.ActualSha256);
        Assert.Equal("Rf1Launcher-v3.0.0-win-x64.zip", stage.Plan?.AssetName);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_responder(request));
        }
    }
}
