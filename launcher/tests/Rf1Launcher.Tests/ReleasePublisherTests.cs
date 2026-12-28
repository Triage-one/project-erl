using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Updating;
using Rf1Launcher.ReleasePublisher.Services;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class ReleasePublisherTests : IDisposable
{
    private readonly string _tempRoot;

    public ReleasePublisherTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "Rf1ReleasePublisherTests", Guid.NewGuid().ToString("N"));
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
    public async Task GenerateAndSign_ProducesModDeltaManifestCompatibleWithUpdater_AndVerifiesEd25519RoundTrip()
    {
        var launcherBuildDir = Path.Combine(_tempRoot, "launcher-build");
        var modPatchDir = Path.Combine(_tempRoot, "mod-patch");
        var stagingDir = Path.Combine(_tempRoot, "staging");
        var keyDir = Path.Combine(_tempRoot, "keys");

        Directory.CreateDirectory(launcherBuildDir);
        Directory.CreateDirectory(Path.Combine(modPatchDir, "GameData", "Vehicles", "F1_1999"));
        Directory.CreateDirectory(Path.Combine(modPatchDir, "GameData", "Locations", "Monza"));
        Directory.CreateDirectory(keyDir);

        await File.WriteAllTextAsync(Path.Combine(launcherBuildDir, "Rf1Launcher.UI.exe"), "mock-exe-binary");
        await File.WriteAllTextAsync(Path.Combine(launcherBuildDir, "Rf1Launcher.Core.dll"), "mock-core-dll");

        var carFile = Path.Combine(modPatchDir, "GameData", "Vehicles", "F1_1999", "car.mas");
        var trackFile = Path.Combine(modPatchDir, "GameData", "Locations", "Monza", "monza.gdb");
        await File.WriteAllBytesAsync(carFile, Encoding.UTF8.GetBytes("car-mas-payload-v3.1.0"));
        await File.WriteAllBytesAsync(trackFile, Encoding.UTF8.GetBytes("monza-gdb-payload-v3.1.0"));

        var expectedCarSha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(carFile))).ToLowerInvariant();
        var expectedTrackSha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(trackFile))).ToLowerInvariant();

        // Generate temporary Ed25519 key pair on disk outside staging
        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var adminKeyPath = Path.Combine(keyDir, "league-admin.json");
        await AdminKeyFile.FromKeyPair(keyPair).SaveAsync(adminKeyPath);

        using var service = new ReleasePublisherService();
        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ReleaseTitle = "F1 Challenge 99-02 v3.1.0",
            ReleaseNotes = "Test release",
            ModId = "F1_Challenge_1999_2002_v3",
            LauncherInputPath = launcherBuildDir,
            ModPatchFolderPath = modPatchDir,
            StagingDirectory = stagingDir,
            IsDraft = true,
            IsPreRelease = false
        };

        // Step 1: Generate SHA-256 & Delta Manifest
        var genResult = await service.GenerateManifestAndHashesAsync(input);

        Assert.True(genResult.Success);
        Assert.True(File.Exists(genResult.ManifestPath));
        Assert.True(File.Exists(genResult.ReleaseHashesPath));
        Assert.True(File.Exists(genResult.ChecksumsPath));
        Assert.True(File.Exists(genResult.ManifestPath + ".sha256"));
        Assert.True(File.Exists(Path.Combine(stagingDir, "Rf1Launcher-v3.1.0-win-x64.zip")));
        Assert.True(File.Exists(Path.Combine(stagingDir, "Rf1Launcher-v3.1.0-win-x64.zip.sha256")));

        // Verify schema compatibility with Rf1Launcher.Core.Updating.ModDeltaManifest
        var manifestJson = await File.ReadAllTextAsync(genResult.ManifestPath, Encoding.UTF8);
        var deserialized = JsonSerializer.Deserialize<ModDeltaManifest>(
            manifestJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(deserialized);
        ModDeltaManifestHelper.ValidateManifest(deserialized!, allowProtectedPaths: false);
        Assert.Equal(1, deserialized!.SchemaVersion);
        Assert.Equal("3.1.0", deserialized.Version);
        Assert.Equal(2, deserialized.Files.Count);

        foreach (var entry in deserialized.Files)
        {
            Assert.DoesNotContain("\\", entry.RelativePath);
            Assert.Contains("/", entry.RelativePath);
            Assert.False(string.IsNullOrWhiteSpace(entry.AssetName));
            Assert.StartsWith(
                "https://github.com/Triage-one/project-erl/releases/download/v3.1.0/",
                entry.DownloadUrl);
            Assert.True(File.Exists(Path.Combine(stagingDir, entry.AssetName!)));
        }

        var carEntry = Assert.Single(deserialized.Files, f => f.RelativePath == "GameData/Vehicles/F1_1999/car.mas");
        Assert.Equal(expectedCarSha, carEntry.Sha256);
        var trackEntry = Assert.Single(deserialized.Files, f => f.RelativePath == "GameData/Locations/Monza/monza.gdb");
        Assert.Equal(expectedTrackSha, trackEntry.Sha256);

        // Verify ModDeltaManifestHelper diff against a fresh target dir detects all 2 files
        var localGameDir = Path.Combine(_tempRoot, "client-game");
        Directory.CreateDirectory(localGameDir);
        var diff = await ModDeltaManifestHelper.ComputeLocalDiffAsync(deserialized, localGameDir);
        Assert.Equal(2, diff.ChangedFiles.Count);
        Assert.Equal(0, diff.SkippedUnchangedCount);

        // Step 2: Sign Manifest with Ed25519 (+ Verify)
        var signResult = await service.SignManifestAndArtifactsAsync(stagingDir, adminKeyPath);

        Assert.True(signResult.Success);
        Assert.Equal(keyPair.KeyId, signResult.KeyId);
        Assert.Contains(signResult.SignedArtifacts, s => s.ArtifactName == "mod-update-manifest.json" && s.Verified);
        Assert.Contains(signResult.SignedArtifacts, s => s.ArtifactName == "release_hashes.json" && s.Verified);
        Assert.Contains(signResult.SignedArtifacts, s => s.ArtifactName == "Rf1Launcher-v3.1.0-win-x64.zip" && s.Verified);

        var sigPath = Path.Combine(stagingDir, "mod-update-manifest.json.sig");
        Assert.True(File.Exists(sigPath));

        var rawManifestBytes = await File.ReadAllBytesAsync(genResult.ManifestPath);
        var sigBase64 = await File.ReadAllTextAsync(sigPath, Encoding.UTF8);
        Assert.True(Ed25519CryptoService.VerifyBase64(rawManifestBytes, sigBase64, keyPair.PublicKey));

        // Tampering a single byte must fail verification
        rawManifestBytes[0] ^= 0xFF;
        Assert.False(Ed25519CryptoService.VerifyBase64(rawManifestBytes, sigBase64, keyPair.PublicKey));

        // Private key must NEVER be copied into staging
        Assert.Empty(Directory.GetFiles(stagingDir, "*admin*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("secret.key")]
    [InlineData("server.pem")]
    [InlineData("league.priv.json")]
    [InlineData("my-private-key.json")]
    [InlineData("admin-keys/league.json")]
    [InlineData(".git/HEAD")]
    [InlineData("sub/.git/config")]
    [InlineData(".gitignore")]
    public async Task GenerateManifest_BlocksPrivateKeysAndGitMetadata(string forbiddenRelativePath)
    {
        var modDir = Path.Combine(_tempRoot, "unsafe-mod");
        var stagingDir = Path.Combine(_tempRoot, "unsafe-staging");
        Directory.CreateDirectory(modDir);

        await File.WriteAllTextAsync(Path.Combine(modDir, "readme.txt"), "ok");

        var forbiddenFullPath = Path.Combine(modDir, forbiddenRelativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(forbiddenFullPath)!);
        await File.WriteAllTextAsync(forbiddenFullPath, "sensitive-or-git-content");

        using var service = new ReleasePublisherService();
        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ModPatchFolderPath = modDir,
            StagingDirectory = stagingDir
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.GenerateManifestAndHashesAsync(input));
        Assert.Contains("Blocked by safety guardrail", ex.Message);
    }

    [Fact]
    public async Task GenerateManifest_BlocksAssetsExceeding2GbGitHubLimit()
    {
        Assert.Equal(2L * 1024 * 1024 * 1024, ReleasePublisherService.MaxGitHubAssetBytes);

        var modDir = Path.Combine(_tempRoot, "huge-mod");
        var stagingDir = Path.Combine(_tempRoot, "huge-staging");
        Directory.CreateDirectory(modDir);

        var hugePath = Path.Combine(modDir, "huge_asset.mas");
        const long overTwoGb = ReleasePublisherService.MaxGitHubAssetBytes + 1;
        CreateSparseFileWithLength(hugePath, overTwoGb);

        using var service = new ReleasePublisherService();
        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ModPatchFolderPath = modDir,
            StagingDirectory = stagingDir
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.GenerateManifestAndHashesAsync(input));
        Assert.Contains("exceeds GitHub's", ex.Message);
    }

    [Fact]
    public async Task PublishToGitHub_MocksApiAndUploadEndpoints_WithDraftAndBearerAuth()
    {
        var modDir = Path.Combine(_tempRoot, "publish-mod");
        var stagingDir = Path.Combine(_tempRoot, "publish-staging");
        var keyDir = Path.Combine(_tempRoot, "publish-keys");
        Directory.CreateDirectory(modDir);
        Directory.CreateDirectory(keyDir);

        await File.WriteAllTextAsync(Path.Combine(modDir, "patch.txt"), "delta-payload");

        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var keyPath = Path.Combine(keyDir, "admin.json");
        await AdminKeyFile.FromKeyPair(keyPair).SaveAsync(keyPath);

        var requests = new List<(string Method, string Url, string? AuthScheme, string? AuthParam, string? Body)>();
        var uploadedAssetNames = new List<string>();

        var handler = new StubPublishHttpHandler(async req =>
        {
            var url = req.RequestUri!.ToString();
            string? body = null;
            if (req.Content is not null && url.Contains("/releases", StringComparison.Ordinal) && !url.Contains("/assets", StringComparison.Ordinal))
            {
                body = await req.Content.ReadAsStringAsync();
            }
            else if (req.Content is not null && url.Contains("/assets", StringComparison.Ordinal))
            {
                // Consume stream to trigger progress callbacks
                _ = await req.Content.ReadAsByteArrayAsync();
            }

            requests.Add((
                req.Method.Method,
                url,
                req.Headers.Authorization?.Scheme,
                req.Headers.Authorization?.Parameter,
                body));

            if (url == "https://api.github.com/repos/Triage-one/project-erl/releases")
            {
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        """{"id":987654,"html_url":"https://github.com/Triage-one/project-erl/releases/tag/v3.1.0"}""",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (url.StartsWith("https://uploads.github.com/repos/Triage-one/project-erl/releases/987654/assets?name=", StringComparison.Ordinal))
            {
                var name = Uri.UnescapeDataString(url.Split("name=")[1]);
                uploadedAssetNames.Add(name);
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("""{"id":1}""", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var service = new ReleasePublisherService(handler);
        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ReleaseTitle = "v3.1.0 Draft",
            ReleaseNotes = "Draft notes",
            ModPatchFolderPath = modDir,
            StagingDirectory = stagingDir,
            IsDraft = true,
            IsPreRelease = false
        };

        await service.GenerateManifestAndHashesAsync(input);
        await service.SignManifestAndArtifactsAsync(stagingDir, keyPath);

        var progressEvents = new List<PublishProgress>();
        var progress = new SynchronousProgress<PublishProgress>(p => progressEvents.Add(p));

        var result = await service.PublishToGitHubAsync(input, "ghp_mock_secret_pat_value", progress);

        Assert.True(result.Success);
        Assert.Equal(987654, result.ReleaseId);
        Assert.True(result.IsDraft);
        Assert.Contains("mod-update-manifest.json", uploadedAssetNames);
        Assert.Contains("mod-update-manifest.json.sig", uploadedAssetNames);
        Assert.Contains("release_hashes.json", uploadedAssetNames);
        Assert.Contains("patch.txt", uploadedAssetNames);

        var createReq = Assert.Single(requests, r => r.Url.EndsWith("/releases", StringComparison.Ordinal));
        Assert.Equal("Bearer", createReq.AuthScheme);
        Assert.Equal("ghp_mock_secret_pat_value", createReq.AuthParam);
        Assert.Contains("\"draft\": true", createReq.Body);
        Assert.Contains("\"prerelease\": false", createReq.Body);
        Assert.Contains("\"tag_name\": \"v3.1.0\"", createReq.Body);

        Assert.Contains(progressEvents, p => p.Stage == "Uploading");
        Assert.Contains(progressEvents, p => p.Stage == "Completed" && p.Percent >= 99.9);
    }

    [Fact]
    public async Task PublishToGitHub_RefusesWhenManifestIsUnsigned()
    {
        var modDir = Path.Combine(_tempRoot, "unsigned-mod");
        var stagingDir = Path.Combine(_tempRoot, "unsigned-staging");
        Directory.CreateDirectory(modDir);
        await File.WriteAllTextAsync(Path.Combine(modDir, "file.txt"), "hello");

        using var service = new ReleasePublisherService(new StubPublishHttpHandler(_ =>
            throw new InvalidOperationException("Should not make HTTP call when unsigned!")));

        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ModPatchFolderPath = modDir,
            StagingDirectory = stagingDir
        };

        await service.GenerateManifestAndHashesAsync(input);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.PublishToGitHubAsync(input, "ghp_test"));
        Assert.Contains("mod-update-manifest.json.sig", ex.Message);
    }

    [Fact]
    public async Task GenerateManifest_ExcludesPerPcAndRuntimeFiles_WithoutFailing()
    {
        var modDir = Path.Combine(_tempRoot, "perpc-mod");
        var stagingDir = Path.Combine(_tempRoot, "perpc-staging");
        Directory.CreateDirectory(modDir);

        // Excluded per-PC / runtime files
        var excludedRelPaths = new[]
        {
            "Config.ini",
            "Config.ini.bak",
            "F1CSpray.ini",
            "F1CSpray.log",
            "rFactor.dxvk-cache",
            "shader.tmp",
            "session.Vcr",
            "UserData/Player/Player.PLR",
            "SavedLogs/2026-12-26_Monza.xml",
            "LauncherData/settings.json",
            "ReplayFridge/Replays/best_lap.Vcr",
            "Plugins/RFE/Log/rfe.log",
            "Plugins/RFE/Config/rfeweather.ini",
            "Plugins/RFE/Scripts/Weather/realtime.ini"
        };

        foreach (var rel in excludedRelPaths)
        {
            var full = Path.Combine(modDir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, "local-pc-data");
        }

        // Valid mod file that SHOULD be included
        var validModFile = Path.Combine(modDir, "GameData", "Vehicles", "F1_1999", "car.hdv");
        Directory.CreateDirectory(Path.GetDirectoryName(validModFile)!);
        await File.WriteAllTextAsync(validModFile, "[GENERAL]\nMass=600\n");

        using var service = new ReleasePublisherService();
        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ModPatchFolderPath = modDir,
            StagingDirectory = stagingDir
        };

        var result = await service.GenerateManifestAndHashesAsync(input);

        Assert.True(result.Success);
        Assert.Equal(excludedRelPaths.Length, result.SkippedPerPcCount);
        Assert.NotNull(result.Manifest);
        var entry = Assert.Single(result.Manifest!.Files);
        Assert.Equal("GameData/Vehicles/F1_1999/car.hdv", entry.RelativePath);

        // Confirm none of the excluded files were staged
        var stagedFiles = Directory.GetFiles(stagingDir);
        Assert.DoesNotContain(stagedFiles, f => Path.GetFileName(f).Contains("Config.ini", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(stagedFiles, f => Path.GetFileName(f).Contains("F1CSpray", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(stagedFiles, f => Path.GetFileName(f).Contains("dxvk-cache", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(stagedFiles, f => Path.GetFileName(f).Contains("UserData", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GenerateManifest_MoreThanTenModFiles_PackagesIntoModPatchZip_AndSignsZip()
    {
        var modDir = Path.Combine(_tempRoot, "multi-mod");
        var stagingDir = Path.Combine(_tempRoot, "multi-staging");
        var keyDir = Path.Combine(_tempRoot, "multi-keys");
        Directory.CreateDirectory(Path.Combine(modDir, "GameData", "Locations", "Monza"));
        Directory.CreateDirectory(keyDir);

        // Add per-PC files that must NOT end up inside ModPatch-v3.1.0.zip
        await File.WriteAllTextAsync(Path.Combine(modDir, "Config.ini"), "VIDEOGUID=test");
        await File.WriteAllTextAsync(Path.Combine(modDir, "rFactor.dxvk-cache"), "cache-bytes");

        // Add 12 legitimate mod files (> 10 threshold)
        for (var i = 1; i <= 12; i++)
        {
            var path = Path.Combine(modDir, "GameData", "Locations", "Monza", $"asset_{i:D2}.gdb");
            await File.WriteAllTextAsync(path, $"track-data-{i}");
        }

        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var keyPath = Path.Combine(keyDir, "admin.json");
        await AdminKeyFile.FromKeyPair(keyPair).SaveAsync(keyPath);

        using var service = new ReleasePublisherService();
        var input = new ReleasePublishInput
        {
            Repository = "Triage-one/project-erl",
            TagName = "v3.1.0",
            ModPatchFolderPath = modDir,
            StagingDirectory = stagingDir
        };

        var genResult = await service.GenerateManifestAndHashesAsync(input);
        Assert.True(genResult.Success);
        Assert.Equal(2, genResult.SkippedPerPcCount);

        var modZipPath = Path.Combine(stagingDir, "ModPatch-v3.1.0.zip");
        Assert.True(File.Exists(modZipPath));
        Assert.True(File.Exists(modZipPath + ".sha256"));

        // Ensure every manifest entry points to ModPatch-v3.1.0.zip and not orphaned loose files
        Assert.NotNull(genResult.Manifest);
        Assert.Equal(12, genResult.Manifest!.Files.Count);
        foreach (var entry in genResult.Manifest.Files)
        {
            Assert.Equal("ModPatch-v3.1.0.zip", entry.AssetName);
            Assert.Equal(
                "https://github.com/Triage-one/project-erl/releases/download/v3.1.0/ModPatch-v3.1.0.zip",
                entry.DownloadUrl);
        }

        // Verify zip contents preserve forward-slash paths and exclude Config.ini / dxvk-cache
        using (var zip = ZipFile.OpenRead(modZipPath))
        {
            Assert.Equal(12, zip.Entries.Count);
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("Config.ini", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("dxvk-cache", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(zip.Entries, e => e.FullName == "GameData/Locations/Monza/asset_01.gdb");
        }

        // Verify release_hashes.json and checksums.txt include ModPatch-v3.1.0.zip
        var checksumsText = await File.ReadAllTextAsync(genResult.ChecksumsPath);
        Assert.Contains("ModPatch-v3.1.0.zip", checksumsText);

        // Sign and verify manifest + ModPatch-v3.1.0.zip
        var signResult = await service.SignManifestAndArtifactsAsync(stagingDir, keyPath);
        Assert.True(signResult.Success);
        Assert.Contains(signResult.SignedArtifacts, s => s.ArtifactName == "mod-update-manifest.json" && s.Verified);
        Assert.Contains(signResult.SignedArtifacts, s => s.ArtifactName == "ModPatch-v3.1.0.zip" && s.Verified);
        Assert.True(File.Exists(modZipPath + ".sig"));
    }

    private static void CreateSparseFileWithLength(string path, long length)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        if (OperatingSystem.IsWindows())
        {
            const uint fsctlSetSparse = 0x000900C4;
            _ = DeviceIoControl(fs.SafeFileHandle, fsctlSetSparse, nint.Zero, 0, nint.Zero, 0, out _, nint.Zero);
        }
        fs.SetLength(length);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        nint lpInBuffer,
        int nInBufferSize,
        nint lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        nint lpOverlapped);

    private sealed class StubPublishHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _responder;

        public StubPublishHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _responder(request);
    }

    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;
        public SynchronousProgress(Action<T> handler) => _handler = handler;
        public void Report(T value) => _handler(value);
    }
}
