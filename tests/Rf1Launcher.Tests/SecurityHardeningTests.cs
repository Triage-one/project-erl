using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Auditing;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Pe;
using Rf1Launcher.Core.Vault;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class SecurityHardeningTests
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static async Task<(string ManifestPath, string SignaturePath)> WriteSignedRawManifestAsync(
        string dir,
        string rawJson,
        Ed25519KeyPair keyPair)
    {
        var manifestPath = Path.Combine(dir, "manifest.json");
        var sigPath = Path.Combine(dir, "manifest.sig");
        var rawBytes = new UTF8Encoding(false).GetBytes(rawJson);
        var sigBase64 = Ed25519CryptoService.SignToBase64(rawBytes, keyPair.PrivateSeed);

        await File.WriteAllBytesAsync(manifestPath, rawBytes);
        await File.WriteAllTextAsync(sigPath, sigBase64, new UTF8Encoding(false));
        return (manifestPath, sigPath);
    }

    [Fact]
    public async Task ManifestVerifier_RejectsSignedManifestWithNullPolicy()
    {
        using var fixture = new MockGameFixture();
        var rawJson = """
            {
              "schemaVersion": 1,
              "modId": "F1_Challenge_1999_2002_v2",
              "generatedUtc": "2026-01-01T00:00:00Z",
              "signerKeyId": "test-key",
              "policy": null,
              "entries": []
            }
            """;

        var (manifestPath, sigPath) = await WriteSignedRawManifestAsync(fixture.RootDir, rawJson, fixture.KeyPair);
        var result = await ManifestVerifier.VerifyFilesAsync(manifestPath, sigPath, fixture.KeyPair.PublicKey);

        Assert.False(result.IsValid);
        Assert.Null(result.Manifest);
        Assert.Contains("schema", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ManifestVerifier_RejectsDuplicateRelativePaths()
    {
        using var fixture = new MockGameFixture();
        var validSha = new string('a', 64);
        var manifest = new LeagueManifest(
            SchemaVersion: 1,
            ModId: "F1_Challenge_1999_2002_v2",
            GeneratedUtc: DateTimeOffset.UtcNow,
            SignerKeyId: "test-key",
            Policy: new ManifestPolicy(),
            Entries:
            [
                new ManifestFileEntry("rFactor.exe", validSha, 256, ManifestFileCategory.CoreBinary),
                new ManifestFileEntry("RFACTOR.EXE", validSha, 256, ManifestFileCategory.CoreBinary)
            ]);

        var rawJson = JsonSerializer.Serialize(manifest, ManifestJsonOptions);
        var (manifestPath, sigPath) = await WriteSignedRawManifestAsync(fixture.RootDir, rawJson, fixture.KeyPair);
        var result = await ManifestVerifier.VerifyFilesAsync(manifestPath, sigPath, fixture.KeyPair.PublicKey);

        Assert.False(result.IsValid);
        Assert.Contains("duplicate", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("not-a-valid-sha256")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("abcdef123456")]
    public async Task ManifestVerifier_RejectsInvalidSha256Hex(string badHex)
    {
        using var fixture = new MockGameFixture();
        var manifest = new LeagueManifest(
            SchemaVersion: 1,
            ModId: "F1_Challenge_1999_2002_v2",
            GeneratedUtc: DateTimeOffset.UtcNow,
            SignerKeyId: "test-key",
            Policy: new ManifestPolicy(),
            Entries:
            [
                new ManifestFileEntry("rFactor.exe", badHex, 256, ManifestFileCategory.CoreBinary)
            ]);

        var rawJson = JsonSerializer.Serialize(manifest, ManifestJsonOptions);
        var (manifestPath, sigPath) = await WriteSignedRawManifestAsync(fixture.RootDir, rawJson, fixture.KeyPair);
        var result = await ManifestVerifier.VerifyFilesAsync(manifestPath, sigPath, fixture.KeyPair.PublicKey);

        Assert.False(result.IsValid);
        Assert.Contains("SHA-256", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("../rFactor.exe")]
    [InlineData("..\\rFactor.exe")]
    [InlineData("sub/rFactor.exe")]
    [InlineData("..")]
    public async Task ProtectedVaultService_RejectsPathTraversalFileName(string traversalFileName)
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var vault = new ProtectedVaultService();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            vault.VerifyGameBinaryAgainstVaultAsync(fixture.GameDir, fixture.VaultDir, traversalFileName));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            vault.RestoreBinaryFromVaultAsync(fixture.VaultDir, fixture.GameDir, traversalFileName));
    }

    [Fact]
    public async Task ProtectedVaultService_InspectVault_RejectsMetadataWithPathTraversal()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();

        var metadataPath = Path.Combine(fixture.VaultDir, ProtectedVaultService.MetadataFileName);
        var badMetadata = new VaultMetadata(
            CreatedUtc: DateTimeOffset.UtcNow,
            SourceGameDir: fixture.GameDir,
            Binaries:
            [
                new VaultBinaryRecord(
                    FileName: "../rFactor.exe",
                    Sha256: new string('a', 64),
                    FileSize: 256,
                    PeInfo: new PeInspectionResult(true, PeHeaderInspector.MachineX86, true, false, 0x0102, 256, new string('a', 64)))
            ]);
        await File.WriteAllTextAsync(metadataPath, JsonSerializer.Serialize(badMetadata, ManifestJsonOptions));

        var vault = new ProtectedVaultService();
        var inspection = await vault.InspectVaultAsync(fixture.VaultDir);

        Assert.True(inspection.Exists);
        Assert.False(inspection.IsValid);
        Assert.Contains(inspection.Issues, i => i.Contains("Invalid vault binary file name", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task IntegrityGateService_RejectsSignedManifestMissingRFactorExe()
    {
        using var fixture = new MockGameFixture();
        var build = await fixture.BuildAndSignManifestAsync();

        // Remove rFactor.exe from the manifest and re-sign it with the trusted key
        var entriesWithoutExe = build.Manifest.Entries
            .Where(e => !string.Equals(e.RelativePath, "rFactor.exe", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var strippedManifest = build.Manifest with { Entries = entriesWithoutExe };
        var rawJson = JsonSerializer.Serialize(strippedManifest, ManifestJsonOptions);
        await WriteSignedRawManifestAsync(fixture.GameDir, rawJson, fixture.KeyPair);

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            vaultDir: null,
            acquireLocks: false);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Contains(result.Violations, v =>
            v.Kind == ViolationKind.MissingTrackedFile &&
            string.Equals(v.RelativePath, "rFactor.exe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PeHeaderInspector_CreateLargeAddressAwareCopy_RejectsSameSourceAndDest_AndNonX86()
    {
        using var fixture = new MockGameFixture(largeAddressAware: false);
        var exePath = Path.Combine(fixture.GameDir, "rFactor.exe");

        // Exact same path must be rejected
        Assert.Throws<ArgumentException>(() =>
            PeHeaderInspector.CreateLargeAddressAwareCopy(exePath, exePath));

        // Equivalent path via ".." must also be rejected
        var equivalentPath = Path.Combine(fixture.GameDir, "UserData", "..", "rFactor.exe");
        Assert.Throws<ArgumentException>(() =>
            PeHeaderInspector.CreateLargeAddressAwareCopy(exePath, equivalentPath));

        // Non-x86 (x64 Machine 0x8664) PE must be rejected
        var x64Path = Path.Combine(fixture.RootDir, "x64.exe");
        var x64Bytes = new byte[0x100];
        x64Bytes[0] = 0x4D;
        x64Bytes[1] = 0x5A;
        BinaryPrimitives.WriteInt32LittleEndian(x64Bytes.AsSpan(0x3C, 4), 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(x64Bytes.AsSpan(0x80, 4), 0x00004550);
        BinaryPrimitives.WriteUInt16LittleEndian(x64Bytes.AsSpan(0x84, 2), 0x8664);
        await File.WriteAllBytesAsync(x64Path, x64Bytes);

        var x64Dest = Path.Combine(fixture.RootDir, "x64.laa.exe");
        Assert.Throws<InvalidDataException>(() =>
            PeHeaderInspector.CreateLargeAddressAwareCopy(x64Path, x64Dest));

        // Valid copy sets LAA on destination while leaving source untouched
        var laaDest = Path.Combine(fixture.RootDir, "rFactor.laa.exe");
        PeHeaderInspector.CreateLargeAddressAwareCopy(exePath, laaDest);

        var sourceInfo = await PeHeaderInspector.InspectFileAsync(exePath);
        var destInfo = await PeHeaderInspector.InspectFileAsync(laaDest);
        Assert.False(sourceInfo.IsLargeAddressAware);
        Assert.True(destInfo.IsLargeAddressAware);
    }

    [Fact]
    public async Task SessionAuditor_SanitizesSessionId_PreventingPathTraversalOrInvalidFileName()
    {
        using var fixture = new MockGameFixture();
        var auditor = new SessionAuditor();
        var snapshot = auditor.SnapshotReplays(fixture.GameDir);

        var maliciousSessionId = @"..\..\evil:id*<>?/\123456789";
        var (auditPath, record) = await auditor.FinalizeAndWriteAuditAsync(
            gameDir: fixture.GameDir,
            auditDir: fixture.AuditDir,
            sessionId: maliciousSessionId,
            driverProfile: "TestDriver",
            startedUtc: DateTimeOffset.UtcNow.AddMinutes(-1),
            endedUtc: DateTimeOffset.UtcNow,
            mode: "DirectIp",
            manifestSha256: "deadbeef",
            integrityGatePassed: true,
            wow64MonitorClean: true,
            violations: Array.Empty<string>(),
            preSessionSnapshot: snapshot);

        Assert.True(File.Exists(auditPath));
        Assert.Equal(Path.GetFullPath(fixture.AuditDir), Path.GetDirectoryName(Path.GetFullPath(auditPath)));

        var fileName = Path.GetFileName(auditPath);
        Assert.DoesNotContain("..", fileName);
        Assert.DoesNotContain(":", fileName);
        Assert.DoesNotContain("*", fileName);
        Assert.EndsWith("_evilid12.json", fileName);
        Assert.Equal(maliciousSessionId, record.SessionId);
    }

    [Theory]
    [InlineData(ManifestBuilder.IoReparseTagSymlink, true)]
    [InlineData(ManifestBuilder.IoReparseTagMountPoint, true)]
    [InlineData(ManifestBuilder.IoReparseTagWof, false)]
    [InlineData(ManifestBuilder.IoReparseTagDedup, false)]
    [InlineData(0x9000001Au, false)] // IO_REPARSE_TAG_CLOUD
    [InlineData(0x9000601Au, false)] // IO_REPARSE_TAG_CLOUD_6 (OneDrive Files On-Demand)
    [InlineData(0x9000301Au, false)] // IO_REPARSE_TAG_CLOUD_3
    public void ManifestBuilder_IsLinkReparseTag_AllowsBenignCloudAndWofTags_WhileFlaggingLinks(
        uint reparseTag,
        bool expectedIsLink)
    {
        Assert.Equal(expectedIsLink, ManifestBuilder.IsLinkReparseTag(reparseTag));
    }

    [Fact]
    public async Task ManifestBuilder_And_IntegrityGate_RejectEscapingNtfsJunction_AndAllowCompactOsFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        // 1. Verify CompactOS (WOF reparse point) file is NOT rejected if compact.exe sets ReparsePoint
        var trackedFile = Path.Combine(fixture.GameDir, "GameData", "Vehicles", "F1_2002", "F1_2002.tbc");
        try
        {
            using var compactProc = Process.Start(new ProcessStartInfo("compact.exe", $"/c /exe:xpress4k \"{trackedFile}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            compactProc?.WaitForExit(5000);
        }
        catch
        {
            // compact.exe unavailable on this host; skip WOF check.
        }

        ManifestBuilder.EnsureNoEscapingSymlink(fixture.GameDir, trackedFile);

        // 2. Verify a real escaping NTFS directory junction inside Plugins\ is STILL strictly rejected
        var outsideDir = Path.Combine(fixture.RootDir, "outside-plugin-dir");
        Directory.CreateDirectory(outsideDir);
        MockGameFixture.WriteText(Path.Combine(outsideDir, "escaped.dll"), "outside-payload");

        var junctionPath = Path.Combine(fixture.GameDir, "Plugins", "EscapedJunction");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{outsideDir}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }))
        {
            mklink?.WaitForExit(5000);
        }

        Assert.True(Directory.Exists(junctionPath));
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                ManifestBuilder.EnsureDirectoryNoEscapingSymlink(fixture.GameDir, junctionPath));

            var gate = new IntegrityGateService();
            var gateResult = await gate.VerifyAndAcquireSessionLeaseAsync(
                fixture.GameDir,
                fixture.KeyPair.PublicKey,
                fixture.VaultDir,
                acquireLocks: false);

            Assert.False(gateResult.Passed);
            Assert.Contains(gateResult.Violations, v =>
                v.Kind == ViolationKind.UnauthorizedPluginFile &&
                v.Message.Contains("outside game directory", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(junctionPath))
            {
                Directory.Delete(junctionPath, recursive: false);
            }
        }
    }
}
