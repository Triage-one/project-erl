using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Updating;
using Rf1Launcher.ReleasePublisher.Services;
using Xunit;
using Xunit.Abstractions;

namespace Rf1Launcher.Tests;

/// <summary>
/// Real loopback HTTP end-to-end verification tests for:
/// - Pass 1: Zero-to-Play fresh full multi-part install + tiny delta-only v4.0.3 update (exact wire byte accounting)
/// - Pass 2: Independent dirty/corrupt+deleted repair, strict idempotency (0 bytes), protected user configs, and Ed25519 sign/verify round-trip
/// - HTTP Range resume across mid-stream connection drops
/// - Disk-space preflight rejection before downloading any bytes
/// - Anti-double-nesting extraction (no rFactor/rFactor/)
/// </summary>
public sealed class FullInstallAndDeltaEndToEndTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _tempRoot;

    public FullInstallAndDeltaEndToEndTests(ITestOutputHelper output)
    {
        _output = output;
        _tempRoot = Path.Combine(Path.GetTempPath(), "Rf1FullDeltaE2E", Guid.NewGuid().ToString("N"));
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

    [Fact]
    public async Task Pass1_FreshFullMultiPartInstall_ThenTinyDeltaUpdate_DownloadsExactDeltaBytesOnly()
    {
        var sourceModDir = Path.Combine(_tempRoot, "source_mod");
        var stagingV402 = Path.Combine(_tempRoot, "staging_v402");
        var stagingV403 = Path.Combine(_tempRoot, "staging_v403");
        var playerGameDir = Path.Combine(_tempRoot, "fresh_player", "rFChallenge99-02_v2", "rFactor");
        var keyPath = Path.Combine(Path.GetTempPath(), $"rf1_e2e_key_pass1_{Guid.NewGuid():N}.json");

        try
        {
            // Create a multi-file base game (~48 KB across 6 files so MaxArchiveSplitBytes=20KB splits into 3 parts!)
            CreateDeterministicFile(Path.Combine(sourceModDir, "rFactor.exe"), 14_000, seed: 11);
            CreateDeterministicFile(Path.Combine(sourceModDir, "d3d9.dll"), 12_000, seed: 22);
            CreateDeterministicFile(Path.Combine(sourceModDir, "F1CSpray.ini"), 1_200, seed: 33);
            CreateDeterministicFile(Path.Combine(sourceModDir, "GameData", "Locations", "terrain.tdf"), 10_000, seed: 44);
            CreateDeterministicFile(Path.Combine(sourceModDir, "GameData", "Locations", "Monza", "monza.tdf"), 6_000, seed: 55);
            CreateDeterministicFile(Path.Combine(sourceModDir, "GameData", "Vehicles", "F1_1999", "ferrari.mas"), 15_000, seed: 66);

            // Generate temporary throwaway Ed25519 key in %TEMP% (deleted in finally)
            var keyPair = Ed25519CryptoService.GenerateKeyPair();
            await AdminKeyFile.FromKeyPair(keyPair).SaveAsync(keyPath);

            using var publisher = new ReleasePublisherService();

            // 1. Build v4.0.2 multi-part Base Game release
            var genV402 = await publisher.GenerateManifestAndHashesAsync(new ReleasePublishInput
            {
                Repository = "Triage-one/project-erl",
                TagName = "v4.0.2",
                ReleaseTitle = "rFChallenge 99-02 v4.0.2",
                ModId = "F1_Challenge_1999_2002_v4",
                ModPatchFolderPath = sourceModDir,
                StagingDirectory = stagingV402,
                IsBaseGameRelease = true,
                MaxArchiveSplitBytes = 20_000
            });
            Assert.True(genV402.Success, genV402.Message);

            var signV402 = await publisher.SignManifestAndArtifactsAsync(stagingV402, keyPath);
            Assert.True(signV402.Success, signV402.Message);

            var basePartZips = Directory.GetFiles(stagingV402, "BaseGame-v4.0.2-part*.zip")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Assert.True(basePartZips.Count >= 2, $"Expected multi-part BaseGame zips, found {basePartZips.Count}");

            // Start real local loopback HTTP server serving both v4.0.2 and v4.0.3 release assets
            using var server = new LoopbackReleaseServer();
            var baseUrl = server.BaseUrl;

            // Rewrite manifest downloadUrls to point to our loopback HTTP server and re-sign with temp key
            var v402ManifestPath = Path.Combine(stagingV402, ReleasePublisherService.ModManifestFileName);
            await RewriteManifestUrlsToLoopbackAndResignAsync(v402ManifestPath, baseUrl, "v4.0.2", keyPair.PrivateSeed);

            var v402Assets = RegisterStagingFilesOnServer(server, stagingV402, "v4.0.2");
            var v402Release = new GitHubReleaseInfo(
                TagName: "v4.0.2",
                Version: "4.0.2",
                Name: "rFChallenge 99-02 v4.0.2",
                Body: "Base game multi-part release",
                HtmlUrl: $"{baseUrl}/releases/tag/v4.0.2",
                PublishedAt: DateTimeOffset.UtcNow,
                Assets: v402Assets);

            // Fresh player starts with NO game directory at all
            Assert.False(Directory.Exists(playerGameDir));
            Assert.True(ModDeltaUpdateService.IsFullGameInstallRequired(playerGameDir));

            using var releaseClient = new GitHubReleaseClient();
            var deltaService = new ModDeltaUpdateService(releaseClient);

            var v402Manifest = JsonSerializer.Deserialize<ModDeltaManifest>(
                await File.ReadAllTextAsync(v402ManifestPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

            var progressEvents = new List<UpdateProgress>();
            var progress = new Progress<UpdateProgress>(p => { lock (progressEvents) { progressEvents.Add(p); } });

            // Execute Pass 1 Step 1: Fresh full multi-part install
            var installResult = await deltaService.ApplyDeltaUpdateAsync(
                v402Release,
                v402Manifest,
                playerGameDir,
                progress);

            Assert.True(installResult.Success, installResult.Message);
            Assert.Equal(6, installResult.FilesUpdated);
            Assert.Equal(0, installResult.FilesSkipped);
            Assert.False(ModDeltaUpdateService.IsFullGameInstallRequired(playerGameDir));
            Assert.False(Directory.Exists(Path.Combine(playerGameDir, "rFactor")), "Double-nested rFactor/rFactor/ must NOT exist");

            long expectedBaseZipBytes = basePartZips.Sum(z => new FileInfo(z).Length);
            long servedBaseBytes = basePartZips.Sum(z => server.GetBytesServed($"/releases/download/v4.0.2/{Path.GetFileName(z)}"));
            Assert.Equal(expectedBaseZipBytes, servedBaseBytes);
            Assert.Equal(expectedBaseZipBytes, installResult.NetworkBytesDownloaded);

            // Verify every installed file matches source SHA-256
            foreach (var entry in v402Manifest.Files)
            {
                var installedPath = Path.Combine(playerGameDir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(installedPath), $"Missing installed file: {entry.RelativePath}");
                var actualSha = await ModDeltaManifestHelper.ComputeFileSha256Async(installedPath);
                Assert.Equal(entry.Sha256, actualSha, ignoreCase: true);
            }

            _output.WriteLine($"[PASS 1 - STEP 1 FULL INSTALL] Parts={basePartZips.Count}, Files={installResult.FilesUpdated}, WireBytes={servedBaseBytes}");

            // Record timestamps & SHA-256 of unchanged base files + add protected user configs
            var unchangedRelPaths = new[]
            {
                "rFactor.exe",
                "d3d9.dll",
                "GameData/Locations/terrain.tdf",
                "GameData/Vehicles/F1_1999/ferrari.mas"
            };
            var originalTimestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            var originalHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pastStamp = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
            foreach (var rel in unchangedRelPaths)
            {
                var full = Path.Combine(playerGameDir, rel.Replace('/', Path.DirectorySeparatorChar));
                File.SetLastWriteTimeUtc(full, pastStamp);
                originalTimestamps[rel] = File.GetLastWriteTimeUtc(full);
                originalHashes[rel] = await ModDeltaManifestHelper.ComputeFileSha256Async(full);
            }

            // Create user configs that must NEVER be touched
            var plrPath = Path.Combine(playerGameDir, "UserData", "Player1", "Player1.PLR");
            var configIniPath = Path.Combine(playerGameDir, "Config.ini");
            var rfeIniPath = Path.Combine(playerGameDir, "Plugins", "RFE", "Config", "rfeweather.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(plrPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(rfeIniPath)!);
            await File.WriteAllTextAsync(plrPath, "DriverName=\"Player1\"\n");
            await File.WriteAllTextAsync(configIniPath, "VideoResW=1920\n");
            await File.WriteAllTextAsync(rfeIniPath, "BroadcastPort = 1975\n");

            // 2. Build v4.0.3 tiny delta update changing ONLY 2 small files (F1CSpray.ini + monza.tdf)
            CreateDeterministicFile(Path.Combine(sourceModDir, "F1CSpray.ini"), 1_250, seed: 133);
            CreateDeterministicFile(Path.Combine(sourceModDir, "GameData", "Locations", "Monza", "monza.tdf"), 6_100, seed: 155);

            var genV403 = await publisher.GenerateManifestAndHashesAsync(new ReleasePublishInput
            {
                Repository = "Triage-one/project-erl",
                TagName = "v4.0.3",
                ReleaseTitle = "rFChallenge 99-02 v4.0.3",
                ModId = "F1_Challenge_1999_2002_v4",
                ModPatchFolderPath = sourceModDir,
                PreviousManifestPath = v402ManifestPath,
                StagingDirectory = stagingV403,
                ForcePackageModAsZip = true
            });
            Assert.True(genV403.Success, genV403.Message);
            Assert.Equal(4, genV403.CarriedForwardUnchangedCount);
            Assert.Equal(2, genV403.DeltaChangedCount);

            var deltaZipPath = Path.Combine(stagingV403, "ModPatch-v4.0.3.zip");
            Assert.True(File.Exists(deltaZipPath));
            using (var dz = ZipFile.OpenRead(deltaZipPath))
            {
                Assert.Equal(2, dz.Entries.Count);
            }

            var v403ManifestPath = Path.Combine(stagingV403, ReleasePublisherService.ModManifestFileName);
            await RewriteOnlyTagUrlsToLoopbackAndResignAsync(v403ManifestPath, baseUrl, "v4.0.3", keyPair.PrivateSeed);

            var v403Assets = RegisterStagingFilesOnServer(server, stagingV403, "v4.0.3");
            var v403Release = new GitHubReleaseInfo(
                TagName: "v4.0.3",
                Version: "4.0.3",
                Name: "rFChallenge 99-02 v4.0.3",
                Body: "Tiny 2-file delta update",
                HtmlUrl: $"{baseUrl}/releases/tag/v4.0.3",
                PublishedAt: DateTimeOffset.UtcNow,
                Assets: v403Assets);

            var v403Manifest = JsonSerializer.Deserialize<ModDeltaManifest>(
                await File.ReadAllTextAsync(v403ManifestPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

            // Reset server counters before applying v4.0.3 delta
            server.ResetCounters();

            var deltaResult = await deltaService.ApplyDeltaUpdateAsync(
                v403Release,
                v403Manifest,
                playerGameDir);

            Assert.True(deltaResult.Success, deltaResult.Message);
            Assert.Equal(2, deltaResult.FilesUpdated);
            Assert.Equal(4, deltaResult.FilesSkipped);

            // CRITICAL ASSERTION: Base archives received ZERO requests / ZERO bytes!
            foreach (var partZip in basePartZips)
            {
                var partRoute = $"/releases/download/v4.0.2/{Path.GetFileName(partZip)}";
                Assert.Equal(0, server.GetRequestCount(partRoute));
                Assert.Equal(0L, server.GetBytesServed(partRoute));
            }

            // ONLY ModPatch-v4.0.3.zip was downloaded, matching exact byte size!
            var deltaZipSize = new FileInfo(deltaZipPath).Length;
            var deltaRoute = "/releases/download/v4.0.3/ModPatch-v4.0.3.zip";
            Assert.Equal(1, server.GetRequestCount(deltaRoute));
            Assert.Equal(deltaZipSize, server.GetBytesServed(deltaRoute));
            Assert.Equal(deltaZipSize, server.TotalBytesServed);
            Assert.Equal(deltaZipSize, deltaResult.NetworkBytesDownloaded);

            // Unchanged files kept their original timestamps AND SHA-256!
            foreach (var rel in unchangedRelPaths)
            {
                var full = Path.Combine(playerGameDir, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert.Equal(originalTimestamps[rel], File.GetLastWriteTimeUtc(full));
                Assert.Equal(originalHashes[rel], await ModDeltaManifestHelper.ComputeFileSha256Async(full));
            }

            // Updated 2 files match new SHA-256
            foreach (var changedRel in new[] { "F1CSpray.ini", "GameData/Locations/Monza/monza.tdf" })
            {
                var expectedEntry = Assert.Single(v403Manifest.Files, f => f.RelativePath == changedRel);
                var installedFull = Path.Combine(playerGameDir, changedRel.Replace('/', Path.DirectorySeparatorChar));
                Assert.Equal(expectedEntry.Sha256, await ModDeltaManifestHelper.ComputeFileSha256Async(installedFull), ignoreCase: true);
            }

            // Protected user configs untouched
            Assert.Equal("DriverName=\"Player1\"\n", await File.ReadAllTextAsync(plrPath));
            Assert.Equal("VideoResW=1920\n", await File.ReadAllTextAsync(configIniPath));
            Assert.Equal("BroadcastPort = 1975\n", await File.ReadAllTextAsync(rfeIniPath));

            _output.WriteLine($"[PASS 1 - STEP 2 DELTA UPDATE] Updated={deltaResult.FilesUpdated}, Skipped={deltaResult.FilesSkipped}, DeltaZipBytes={deltaZipSize}, ServerTotalBytes={server.TotalBytesServed}, BasePartBytes=0");
        }
        finally
        {
            TryDeleteFile(keyPath);
        }
    }

    [Fact]
    public async Task Pass2_IndependentDirtyRepair_Idempotency_AndEd25519RoundTrip()
    {
        var sourceModDir = Path.Combine(_tempRoot, "pass2_source");
        var stagingBase = Path.Combine(_tempRoot, "pass2_staging_base");
        var stagingDelta = Path.Combine(_tempRoot, "pass2_staging_delta");
        var installedDir = Path.Combine(_tempRoot, "pass2_installed", "rFactor");
        var keyPath = Path.Combine(Path.GetTempPath(), $"rf1_e2e_key_pass2_{Guid.NewGuid():N}.json");

        try
        {
            // 4 files split into 2 distinct base parts (~15 KB per part)
            CreateDeterministicFile(Path.Combine(sourceModDir, "a_core.bin"), 12_000, seed: 201);
            CreateDeterministicFile(Path.Combine(sourceModDir, "b_engine.bin"), 12_000, seed: 202);
            CreateDeterministicFile(Path.Combine(sourceModDir, "y_track.tdf"), 12_000, seed: 203);
            CreateDeterministicFile(Path.Combine(sourceModDir, "z_spray.ini"), 1_500, seed: 204);

            var keyPair = Ed25519CryptoService.GenerateKeyPair();
            await AdminKeyFile.FromKeyPair(keyPair).SaveAsync(keyPath);

            using var publisher = new ReleasePublisherService();

            // Build 2-part base release
            var genBase = await publisher.GenerateManifestAndHashesAsync(new ReleasePublishInput
            {
                Repository = "Triage-one/project-erl",
                TagName = "v4.0.2",
                ModId = "F1_Challenge_1999_2002_v4",
                ModPatchFolderPath = sourceModDir,
                StagingDirectory = stagingBase,
                IsBaseGameRelease = true,
                MaxArchiveSplitBytes = 25_000
            });
            Assert.True(genBase.Success);

            var signBase = await publisher.SignManifestAndArtifactsAsync(stagingBase, keyPath);
            Assert.True(signBase.Success);
            Assert.All(signBase.SignedArtifacts, s => Assert.True(s.Verified));

            var baseParts = Directory.GetFiles(stagingBase, "BaseGame-v4.0.2-part*.zip")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Assert.Equal(2, baseParts.Count);

            using var server = new LoopbackReleaseServer();
            var baseUrl = server.BaseUrl;

            var baseManifestPath = Path.Combine(stagingBase, ReleasePublisherService.ModManifestFileName);
            await RewriteManifestUrlsToLoopbackAndResignAsync(baseManifestPath, baseUrl, "v4.0.2", keyPair.PrivateSeed);
            RegisterStagingFilesOnServer(server, stagingBase, "v4.0.2");

            // Build v4.0.3 delta updating ONLY z_spray.ini
            CreateDeterministicFile(Path.Combine(sourceModDir, "z_spray.ini"), 1_500, seed: 299);
            var genDelta = await publisher.GenerateManifestAndHashesAsync(new ReleasePublishInput
            {
                Repository = "Triage-one/project-erl",
                TagName = "v4.0.3",
                ModId = "F1_Challenge_1999_2002_v4",
                ModPatchFolderPath = sourceModDir,
                PreviousManifestPath = baseManifestPath,
                StagingDirectory = stagingDelta,
                ForcePackageModAsZip = true
            });
            Assert.True(genDelta.Success);
            Assert.Equal(3, genDelta.CarriedForwardUnchangedCount);
            Assert.Equal(1, genDelta.DeltaChangedCount);

            var signDelta = await publisher.SignManifestAndArtifactsAsync(stagingDelta, keyPath);
            Assert.True(signDelta.Success);
            Assert.Contains(signDelta.SignedArtifacts, a => a.ArtifactName == "mod-update-manifest.json" && a.Verified);
            Assert.Contains(signDelta.SignedArtifacts, a => a.ArtifactName == "ModPatch-v4.0.3.zip" && a.Verified);

            var deltaManifestPath = Path.Combine(stagingDelta, ReleasePublisherService.ModManifestFileName);
            await RewriteOnlyTagUrlsToLoopbackAndResignAsync(deltaManifestPath, baseUrl, "v4.0.3", keyPair.PrivateSeed);
            var deltaAssets = RegisterStagingFilesOnServer(server, stagingDelta, "v4.0.3");

            // Also test full Ed25519 check via GitHubReleaseClient stubbed to return loopback release + real HTTP download of manifest + .sig!
            var apiPayload = JsonSerializer.Serialize(new
            {
                tag_name = "v4.0.3",
                name = "rFChallenge 99-02 v4.0.3",
                body = "Pass 2 delta release",
                html_url = $"{baseUrl}/releases/tag/v4.0.3",
                published_at = DateTimeOffset.UtcNow,
                assets = deltaAssets.Select(a => new
                {
                    name = a.Name,
                    size = a.Size,
                    browser_download_url = a.BrowserDownloadUrl,
                    digest = a.Digest
                }).ToList()
            });

            using var routingHandler = new ApiToLoopbackHandler(apiPayload);
            using var client = new GitHubReleaseClient(routingHandler);
            var service = new ModDeltaUpdateService(client);

            // Initial clean install to v4.0.3 (verifying Ed25519 signature with our temporary public key!)
            var checkInitial = await service.CheckForModDeltaAsync(
                "Triage-one",
                "project-erl",
                installedDir,
                "v0.0.0",
                trustedPublicKey: keyPair.PublicKey);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, checkInitial.Status);
            Assert.True(checkInitial.SignatureVerified);
            Assert.Equal(4, checkInitial.ChangedFiles.Count);

            var initialApply = await service.ApplyDeltaUpdateAsync(checkInitial, installedDir);
            Assert.True(initialApply.Success, initialApply.Message);
            Assert.Equal(4, initialApply.FilesUpdated);

            // Add protected user configs
            var plrPath = Path.Combine(installedDir, "UserData", "LeagueDriver", "LeagueDriver.PLR");
            var logPath = Path.Combine(installedDir, "SavedLogs", "race01.xml");
            var cfgPath = Path.Combine(installedDir, "Config.ini");
            var rfePath = Path.Combine(installedDir, "Plugins", "RFE", "Config", "rfeweather.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(plrPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(rfePath)!);
            await File.WriteAllTextAsync(plrPath, "LeagueDriverPLR=OK");
            await File.WriteAllTextAsync(logPath, "<RaceResult/>");
            await File.WriteAllTextAsync(cfgPath, "ShaderLevel=3");
            await File.WriteAllTextAsync(rfePath, "BroadcastPort=1975");

            // Corrupt 1 file (z_spray.ini — SAME byte length to prove SHA-256 detection!)
            var sprayInstalled = Path.Combine(installedDir, "z_spray.ini");
            var corruptedBytes = await File.ReadAllBytesAsync(sprayInstalled);
            corruptedBytes[0] ^= 0xFF;
            corruptedBytes[^1] ^= 0xFF;
            await File.WriteAllBytesAsync(sprayInstalled, corruptedBytes);

            // Delete 1 file (y_track.tdf — lives in BaseGame-v4.0.2-part2.zip, NOT part1!)
            var trackInstalled = Path.Combine(installedDir, "y_track.tdf");
            File.Delete(trackInstalled);

            // Reset counters and run Dirty Repair
            server.ResetCounters();
            var checkDirty = await service.CheckForModDeltaAsync(
                "Triage-one",
                "project-erl",
                installedDir,
                "v4.0.3",
                trustedPublicKey: keyPair.PublicKey);

            Assert.Equal(UpdateCheckStatus.UpdateAvailable, checkDirty.Status);
            Assert.True(checkDirty.SignatureVerified);
            Assert.Equal(2, checkDirty.ChangedFiles.Count);
            Assert.Equal(2, checkDirty.SkippedUnchangedCount);

            var repairResult = await service.ApplyDeltaUpdateAsync(checkDirty, installedDir);
            Assert.True(repairResult.Success, repairResult.Message);
            Assert.Equal(2, repairResult.FilesUpdated);
            Assert.Equal(2, repairResult.FilesSkipped);

            // Unrelated base part1 MUST NOT have been downloaded (0 requests, 0 bytes)!
            var part1Route = "/releases/download/v4.0.2/BaseGame-v4.0.2-part1.zip";
            var part2Route = "/releases/download/v4.0.2/BaseGame-v4.0.2-part2.zip";
            var deltaRoute = "/releases/download/v4.0.3/ModPatch-v4.0.3.zip";
            Assert.Equal(0, server.GetRequestCount(part1Route));
            Assert.Equal(0L, server.GetBytesServed(part1Route));
            Assert.Equal(1, server.GetRequestCount(part2Route));
            Assert.Equal(1, server.GetRequestCount(deltaRoute));

            long expectedRepairWire = new FileInfo(baseParts[1]).Length + new FileInfo(Path.Combine(stagingDelta, "ModPatch-v4.0.3.zip")).Length;
            Assert.Equal(expectedRepairWire, repairResult.NetworkBytesDownloaded);

            // Verify both repaired files match source SHA-256 and user configs are intact
            Assert.Equal(
                await ModDeltaManifestHelper.ComputeFileSha256Async(Path.Combine(sourceModDir, "z_spray.ini")),
                await ModDeltaManifestHelper.ComputeFileSha256Async(sprayInstalled));
            Assert.Equal(
                await ModDeltaManifestHelper.ComputeFileSha256Async(Path.Combine(sourceModDir, "y_track.tdf")),
                await ModDeltaManifestHelper.ComputeFileSha256Async(trackInstalled));
            Assert.Equal("LeagueDriverPLR=OK", await File.ReadAllTextAsync(plrPath));
            Assert.Equal("<RaceResult/>", await File.ReadAllTextAsync(logPath));
            Assert.Equal("ShaderLevel=3", await File.ReadAllTextAsync(cfgPath));
            Assert.Equal("BroadcastPort=1975", await File.ReadAllTextAsync(rfePath));

            _output.WriteLine($"[PASS 2 - DIRTY REPAIR] Repaired={repairResult.FilesUpdated}, Skipped={repairResult.FilesSkipped}, Part1Bytes=0, RepairWireBytes={repairResult.NetworkBytesDownloaded}");

            // Immediately re-run when already up-to-date -> strictly idempotent (0 files / 0 archive bytes)!
            server.ResetCounters();
            var checkIdempotent = await service.CheckForModDeltaAsync(
                "Triage-one",
                "project-erl",
                installedDir,
                "v4.0.3",
                trustedPublicKey: keyPair.PublicKey);

            Assert.Equal(UpdateCheckStatus.UpToDate, checkIdempotent.Status);
            Assert.Empty(checkIdempotent.ChangedFiles);
            Assert.Equal(4, checkIdempotent.SkippedUnchangedCount);

            var applyIdempotent = await service.ApplyDeltaUpdateAsync(checkIdempotent, installedDir);
            Assert.True(applyIdempotent.Success);
            Assert.Equal(0, applyIdempotent.FilesUpdated);
            Assert.Equal(0L, applyIdempotent.BytesDownloaded);
            Assert.Equal(0L, applyIdempotent.NetworkBytesDownloaded);
            Assert.Equal(0, server.GetRequestCount(part1Route));
            Assert.Equal(0, server.GetRequestCount(part2Route));
            Assert.Equal(0, server.GetRequestCount(deltaRoute));

            _output.WriteLine($"[PASS 2 - IDEMPOTENT RERUN] Status={checkIdempotent.Status}, Updated=0, ArchiveBytes=0");

            // Ed25519 tamper check: reject tampered manifest with wrong public key / tampered bytes
            var otherKey = Ed25519CryptoService.GenerateKeyPair();
            var tamperedCheck = await service.CheckForModDeltaAsync(
                "Triage-one",
                "project-erl",
                installedDir,
                "v4.0.3",
                trustedPublicKey: otherKey.PublicKey);
            Assert.Equal(UpdateCheckStatus.Error, tamperedCheck.Status);
            Assert.Contains("Ed25519 signature verification failed", tamperedCheck.Message, StringComparison.OrdinalIgnoreCase);

            _output.WriteLine($"[PASS 2 - ED25519 VERIFY] ValidKey=Verified, WrongKey=Rejected");
        }
        finally
        {
            TryDeleteFile(keyPath);
        }
    }

    [Fact]
    public async Task HttpRangeResume_MidStreamDrop_ResumesFromOffsetAndCompletesExactSha256()
    {
        var payload = new byte[320 * 1024];
        new Random(4242).NextBytes(payload);
        var expectedSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var dropAfterBytes = 131_072; // Drop TCP stream cleanly after 128 KB on first attempt

        using var server = new LoopbackReleaseServer();
        server.RegisterBytes("/resumable/BaseGame-part1.zip", payload, dropFirstRequestAfterBytes: dropAfterBytes);

        var destFile = Path.Combine(_tempRoot, "resumed.zip");
        using var client = new GitHubReleaseClient();

        var transfer = await client.DownloadFileWithResultAsync(
            $"{server.BaseUrl}/resumable/BaseGame-part1.zip",
            destFile,
            maxRetries: 3,
            initialBackoff: TimeSpan.FromMilliseconds(20));

        Assert.True(transfer.ResumedFromPartial, "Expected HTTP Range 206 resume on retry");
        Assert.Equal(payload.Length, transfer.FinalFileSize);
        Assert.Equal(payload.Length, transfer.NetworkBytesTransferred);
        Assert.Equal(2, server.GetRequestCount("/resumable/BaseGame-part1.zip"));
        Assert.True(server.SawRangeHeader("/resumable/BaseGame-part1.zip"));
        Assert.False(File.Exists(destFile + ".part"), "Temporary .part file must be moved/cleaned after completion");

        var actualSha = await ModDeltaManifestHelper.ComputeFileSha256Async(destFile);
        Assert.Equal(expectedSha, actualSha);

        _output.WriteLine($"[RANGE RESUME] Requests=2, DroppedAt={dropAfterBytes}, TotalWireBytes={transfer.NetworkBytesTransferred}, FinalSize={transfer.FinalFileSize}, SHA256=OK");
    }

    [Fact]
    public async Task DiskSpacePreflight_InsufficientSpace_FailsBeforeAnyHttpRequest()
    {
        using var server = new LoopbackReleaseServer();
        var dummyBytes = new byte[64 * 1024];
        new Random(99).NextBytes(dummyBytes);
        var sha = Convert.ToHexString(SHA256.HashData(dummyBytes)).ToLowerInvariant();
        server.RegisterBytes("/releases/download/v4.0.3/big.bin", dummyBytes);

        var release = new GitHubReleaseInfo(
            "v4.0.3", "4.0.3", "v4.0.3", "", $"{server.BaseUrl}/releases/tag/v4.0.3", DateTimeOffset.UtcNow,
            [new GitHubReleaseAsset("big.bin", dummyBytes.Length, $"{server.BaseUrl}/releases/download/v4.0.3/big.bin")]);

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_Challenge_1999_2002_v4",
            Version = "4.0.3",
            Files =
            [
                new ModDeltaFileEntry
                {
                    RelativePath = "big.bin",
                    Sha256 = sha,
                    Size = dummyBytes.Length,
                    AssetName = "big.bin",
                    DownloadUrl = $"{server.BaseUrl}/releases/download/v4.0.3/big.bin"
                }
            ]
        };

        using var client = new GitHubReleaseClient();
        // Simulate only 1024 bytes free on disk
        var service = new ModDeltaUpdateService(client, availableFreeSpaceProvider: _ => 1024L);
        var targetDir = Path.Combine(_tempRoot, "low_disk_target");

        var result = await service.ApplyDeltaUpdateAsync(release, manifest, targetDir);

        Assert.False(result.Success);
        Assert.Contains("Insufficient", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, server.GetRequestCount("/releases/download/v4.0.3/big.bin"));
        Assert.Equal(0L, server.TotalBytesServed);
        Assert.Equal(0L, result.NetworkBytesDownloaded);
    }

    [Fact]
    public async Task WrappedFullPackArchive_ExtractsDirectlyIntoGameDir_WithZeroDoubleNesting()
    {
        var zipPath = Path.Combine(_tempRoot, "wrapped_fullpack.zip");
        var exeBytes = Encoding.UTF8.GetBytes("mock-rfactor-exe-binary");
        var tdfBytes = Encoding.UTF8.GetBytes("RumbleDryGrip=0.95");
        var exeSha = Convert.ToHexString(SHA256.HashData(exeBytes)).ToLowerInvariant();
        var tdfSha = Convert.ToHexString(SHA256.HashData(tdfBytes)).ToLowerInvariant();

        // Package entries inside rFChallenge99-02_v2/rFactor/... (wrapped friends archive layout)
        using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            WriteZipBytes(z, "rFChallenge99-02_v2/rFactor/rFactor.exe", exeBytes);
            WriteZipBytes(z, "rFChallenge99-02_v2/rFactor/GameData/Locations/terrain.tdf", tdfBytes);
        }

        using var server = new LoopbackReleaseServer();
        var zipBytes = await File.ReadAllBytesAsync(zipPath);
        server.RegisterBytes("/releases/download/v4.0.2/BaseGame-v4.0.2.zip", zipBytes);

        var release = new GitHubReleaseInfo(
            "v4.0.2", "4.0.2", "v4.0.2", "", $"{server.BaseUrl}/releases/tag/v4.0.2", DateTimeOffset.UtcNow,
            [new GitHubReleaseAsset("BaseGame-v4.0.2.zip", zipBytes.Length, $"{server.BaseUrl}/releases/download/v4.0.2/BaseGame-v4.0.2.zip")]);

        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = "F1_Challenge_1999_2002_v4",
            Version = "4.0.2",
            Files =
            [
                new ModDeltaFileEntry { RelativePath = "rFactor.exe", Sha256 = exeSha, Size = exeBytes.Length, AssetName = "BaseGame-v4.0.2.zip", DownloadUrl = $"{server.BaseUrl}/releases/download/v4.0.2/BaseGame-v4.0.2.zip" },
                new ModDeltaFileEntry { RelativePath = "GameData/Locations/terrain.tdf", Sha256 = tdfSha, Size = tdfBytes.Length, AssetName = "BaseGame-v4.0.2.zip", DownloadUrl = $"{server.BaseUrl}/releases/download/v4.0.2/BaseGame-v4.0.2.zip" }
            ]
        };

        var targetGameDir = Path.Combine(_tempRoot, "clean_root", "rFChallenge99-02_v2", "rFactor");
        using var client = new GitHubReleaseClient();
        var service = new ModDeltaUpdateService(client);

        var result = await service.ApplyDeltaUpdateAsync(release, manifest, targetGameDir);

        Assert.True(result.Success, result.Message);
        Assert.Equal(2, result.FilesUpdated);
        Assert.True(File.Exists(Path.Combine(targetGameDir, "rFactor.exe")));
        Assert.True(File.Exists(Path.Combine(targetGameDir, "GameData", "Locations", "terrain.tdf")));
        Assert.False(Directory.Exists(Path.Combine(targetGameDir, "rFactor")));
        Assert.False(Directory.Exists(Path.Combine(targetGameDir, "rFChallenge99-02_v2")));
    }

    private static void CreateDeterministicFile(string path, int length, int seed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var buf = new byte[length];
        new Random(seed).NextBytes(buf);
        File.WriteAllBytes(path, buf);
    }

    private static void WriteZipBytes(ZipArchive archive, string entryName, byte[] data)
    {
        var e = archive.CreateEntry(entryName, CompressionLevel.Fastest);
        using var s = e.Open();
        s.Write(data, 0, data.Length);
    }

    private static List<GitHubReleaseAsset> RegisterStagingFilesOnServer(
        LoopbackReleaseServer server,
        string stagingDir,
        string tag)
    {
        var assets = new List<GitHubReleaseAsset>();
        foreach (var file in Directory.GetFiles(stagingDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(file);
            var bytes = File.ReadAllBytes(file);
            var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var route = $"/releases/download/{tag}/{name}";
            server.RegisterBytes(route, bytes);
            assets.Add(new GitHubReleaseAsset(name, bytes.Length, $"{server.BaseUrl}{route}", $"sha256:{sha}"));
        }
        return assets;
    }

    private static async Task RewriteManifestUrlsToLoopbackAndResignAsync(
        string manifestPath,
        string loopbackBaseUrl,
        string tag,
        byte[] privateSeed)
    {
        var json = await File.ReadAllTextAsync(manifestPath, Encoding.UTF8);
        var rewritten = json.Replace(
            $"https://github.com/Triage-one/project-erl/releases/download/{tag}/",
            $"{loopbackBaseUrl}/releases/download/{tag}/",
            StringComparison.OrdinalIgnoreCase);
        var utf8NoBom = new UTF8Encoding(false);
        await File.WriteAllTextAsync(manifestPath, rewritten, utf8NoBom);
        var sig = Ed25519CryptoService.SignToBase64(await File.ReadAllBytesAsync(manifestPath), privateSeed);
        await File.WriteAllTextAsync(manifestPath + ".sig", sig, utf8NoBom);
    }

    private static async Task RewriteOnlyTagUrlsToLoopbackAndResignAsync(
        string manifestPath,
        string loopbackBaseUrl,
        string tag,
        byte[] privateSeed)
    {
        await RewriteManifestUrlsToLoopbackAndResignAsync(manifestPath, loopbackBaseUrl, tag, privateSeed);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    /// <summary>
    /// Routes GitHub API /releases/latest to a mock JSON payload while forwarding all loopback
    /// asset downloads directly to the real HttpClientHandler (real TCP sockets).
    /// </summary>
    private sealed class ApiToLoopbackHandler(string latestReleaseJson) : HttpMessageHandler
    {
        private readonly HttpClientHandler _inner = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null &&
                request.RequestUri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(latestReleaseJson, Encoding.UTF8, "application/json")
                };
                resp.Headers.Add("X-RateLimit-Remaining", "59");
                return Task.FromResult(resp);
            }

            var invoker = new HttpMessageInvoker(_inner, disposeHandler: false);
            return invoker.SendAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Real local TCP loopback HTTP server (HttpListener) that serves release assets,
    /// supports HTTP Range (206 Partial Content), optional mid-stream drop injection,
    /// and tracks exact request counts & bytes transmitted per route.
    /// </summary>
    private sealed class LoopbackReleaseServer : IDisposable
    {
        private sealed record ServedAsset(byte[] Data, int? DropFirstAfterBytes);

        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loopTask;
        private readonly ConcurrentDictionary<string, ServedAsset> _assets = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int> _requestCounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, long> _bytesServed = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> _rangeSeen = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int> _dropCounters = new(StringComparer.OrdinalIgnoreCase);

        public string BaseUrl { get; }
        public long TotalBytesServed => _bytesServed.Values.Sum();

        public LoopbackReleaseServer()
        {
            var port = GetFreeTcpPort();
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loopTask = Task.Run(() => ServeLoopAsync(_cts.Token));
        }

        public void RegisterBytes(string route, byte[] bytes, int? dropFirstRequestAfterBytes = null)
        {
            _assets[route] = new ServedAsset(bytes, dropFirstRequestAfterBytes);
        }

        public void ResetCounters()
        {
            _requestCounts.Clear();
            _bytesServed.Clear();
            _rangeSeen.Clear();
        }

        public int GetRequestCount(string route) => _requestCounts.TryGetValue(route, out var c) ? c : 0;
        public long GetBytesServed(string route) => _bytesServed.TryGetValue(route, out var b) ? b : 0;
        public bool SawRangeHeader(string route) => _rangeSeen.TryGetValue(route, out var s) && s;

        private async Task ServeLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync();
                }
                catch
                {
                    break;
                }

                _ = Task.Run(() => HandleContextAsync(ctx), ct);
            }
        }

        private async Task HandleContextAsync(HttpListenerContext ctx)
        {
            var route = ctx.Request.Url?.AbsolutePath ?? "/";
            _requestCounts.AddOrUpdate(route, 1, (_, old) => old + 1);

            try
            {
                if (!_assets.TryGetValue(route, out var asset))
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }

                var data = asset.Data;
                long start = 0;
                long end = data.Length - 1;
                var isPartial = false;

                var rangeHeader = ctx.Request.Headers["Range"];
                if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    _rangeSeen[route] = true;
                    var spec = rangeHeader["bytes=".Length..].Trim();
                    var parts = spec.Split('-');
                    if (long.TryParse(parts[0], out var parsedStart))
                    {
                        if (parsedStart >= data.Length)
                        {
                            ctx.Response.StatusCode = 416;
                            ctx.Response.Close();
                            return;
                        }
                        start = parsedStart;
                        if (parts.Length > 1 && long.TryParse(parts[1], out var parsedEnd))
                        {
                            end = Math.Min(parsedEnd, data.Length - 1);
                        }
                        isPartial = true;
                    }
                }

                var lengthToSend = (int)(end - start + 1);
                ctx.Response.Headers["Accept-Ranges"] = "bytes";
                ctx.Response.ContentType = "application/octet-stream";

                if (isPartial)
                {
                    ctx.Response.StatusCode = 206;
                    ctx.Response.Headers["Content-Range"] = $"bytes {start}-{end}/{data.Length}";
                }
                else
                {
                    ctx.Response.StatusCode = 200;
                }

                ctx.Response.ContentLength64 = lengthToSend;

                var attemptNum = _dropCounters.AddOrUpdate(route, 1, (_, old) => old + 1);
                if (attemptNum == 1 && asset.DropFirstAfterBytes.HasValue && asset.DropFirstAfterBytes.Value < lengthToSend)
                {
                    var partialLen = asset.DropFirstAfterBytes.Value;
                    await ctx.Response.OutputStream.WriteAsync(data, (int)start, partialLen);
                    await ctx.Response.OutputStream.FlushAsync();
                    _bytesServed.AddOrUpdate(route, partialLen, (_, old) => old + partialLen);
                    // Abruptly abort response to simulate mid-stream TCP drop
                    ctx.Response.Abort();
                    return;
                }

                await ctx.Response.OutputStream.WriteAsync(data, (int)start, lengthToSend);
                await ctx.Response.OutputStream.FlushAsync();
                _bytesServed.AddOrUpdate(route, lengthToSend, (_, old) => old + lengthToSend);
                ctx.Response.Close();
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { }
            }
        }

        private static int GetFreeTcpPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            try { _loopTask.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }
}
