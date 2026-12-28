using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class IntegrityGateTests
{
    [Fact]
    public async Task ValidMockMod_VaultBaseline_AndSignedManifest_PassesVerification_VerifiedAndLocked()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        var gate = new IntegrityGateService();

        // Mode 1: Verified (without holding locks)
        var verifiedResult = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.True(verifiedResult.Passed);
        Assert.Equal(VerificationBadgeState.Verified, verifiedResult.BadgeState);
        Assert.Equal(build.ManifestSha256, verifiedResult.ManifestSha256);
        Assert.Empty(verifiedResult.Violations);
        Assert.Null(verifiedResult.Lease);
        Assert.True(verifiedResult.VerifiedFileCount > 0);

        // Mode 2: Locked (single-pass lock lease)
        var lockedResult = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: true);

        using var lease = lockedResult.Lease;
        Assert.True(lockedResult.Passed);
        Assert.Equal(VerificationBadgeState.Locked, lockedResult.BadgeState);
        Assert.NotNull(lease);
        Assert.True(lease.IsActive);
        Assert.Equal(lockedResult.VerifiedFileCount, lease.LockedFileCount);
    }

    [Theory]
    [InlineData("GameData/Vehicles/F1_2002/F1_2002.tbc")]
    [InlineData("GameData/Vehicles/F1_2002/Williams/FW24.hdv")]
    [InlineData("GameData/Vehicles/F1_2002/Williams/F1_2002_Std_engine.ini")]
    public async Task ModifiedPhysicsOrEngineFile_IsBlocked_HashMismatch(string relativePath)
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        var targetPath = Path.Combine(fixture.GameDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        await File.AppendAllTextAsync(targetPath, "\r\n// tampered physics value\r\n");

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: true);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Null(result.Lease);
        Assert.Contains(result.Violations, v =>
            v.Kind == ViolationKind.HashMismatch &&
            string.Equals(v.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AlteredManifestJson_EvenWithRecalculatedSha256_IsBlocked_InvalidSignature()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        // Tamper with a tracked file and recalculate its SHA-256 + SizeBytes in manifest.json without re-signing
        const string targetRel = "GameData/Vehicles/F1_2002/Williams/FW24.hdv";
        var targetPath = Path.Combine(fixture.GameDir, targetRel.Replace('/', Path.DirectorySeparatorChar));
        await File.WriteAllTextAsync(targetPath, "[GENERAL]\r\nMass=450.0\r\n");

        var newBytes = await File.ReadAllBytesAsync(targetPath);
        var newSha = Convert.ToHexString(SHA256.HashData(newBytes)).ToLowerInvariant();

        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        var manifest = JsonSerializer.Deserialize<LeagueManifest>(
            await File.ReadAllTextAsync(build.ManifestPath), jsonOptions)!;

        var tamperedEntries = manifest.Entries
            .Select(e => string.Equals(e.RelativePath, targetRel, StringComparison.OrdinalIgnoreCase)
                ? e with { Sha256 = newSha, SizeBytes = newBytes.LongLength }
                : e)
            .ToList();

        var tamperedManifest = manifest with { Entries = tamperedEntries };
        await File.WriteAllTextAsync(build.ManifestPath, JsonSerializer.Serialize(tamperedManifest, jsonOptions), new UTF8Encoding(false));

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Contains(result.Violations, v => v.Kind == ViolationKind.InvalidSignature);
    }

    [Fact]
    public async Task WrongSignature_IsBlocked_InvalidSignature()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        var badSig = new byte[64];
        RandomNumberGenerator.Fill(badSig);
        await File.WriteAllTextAsync(build.SignaturePath, Convert.ToBase64String(badSig));

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Contains(result.Violations, v => v.Kind == ViolationKind.InvalidSignature);
    }

    [Fact]
    public async Task UntrustedEd25519Key_IsBlocked_InvalidSignature()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        var otherKey = Ed25519CryptoService.GenerateKeyPair();
        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            otherKey.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Contains(result.Violations, v => v.Kind == ViolationKind.InvalidSignature);
    }

    [Theory]
    [InlineData("d3d9.dll", ViolationKind.UnauthorizedRootDll)]
    [InlineData("dinput8.dll", ViolationKind.UnauthorizedRootDll)]
    [InlineData("Plugins/rogue.asi", ViolationKind.UnauthorizedPluginFile)]
    [InlineData("Plugins/RFE/Log/rogue.dll", ViolationKind.UnauthorizedPluginFile)]
    public async Task RogueRootDllOrPluginFile_IsBlocked(string rogueRelPath, ViolationKind expectedViolation)
    {
        using var fixture = new MockGameFixture(includeDxvkD3d9: false);
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        var roguePath = Path.Combine(fixture.GameDir, rogueRelPath.Replace('/', Path.DirectorySeparatorChar));
        MockGameFixture.WriteText(roguePath, "rogue-binary-payload");

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Contains(result.Violations, v =>
            v.Kind == expectedViolation &&
            string.Equals(v.RelativePath, rogueRelPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task BenignRfeLogTxt_IsAllowed_AfterSigning()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        // Add another benign .txt/.log file inside Plugins/RFE/Log/ after signing
        MockGameFixture.WriteText(
            Path.Combine(fixture.GameDir, "Plugins", "RFE", "Log", "RFETire", "race_2.log"),
            "lap 1 tire wear");

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.True(result.Passed);
        Assert.Equal(VerificationBadgeState.Verified, result.BadgeState);
    }

    [Fact]
    public async Task RfeWeatherIniRuntimeMutation_IsAllowed_WhileOtherPluginConfigFilesRemainProtected()
    {
        using var fixture = new MockGameFixture();
        var weatherIni = Path.Combine(fixture.GameDir, "Plugins", "RFE", "Config", "rfeweather.ini");
        var tireIni = Path.Combine(fixture.GameDir, "Plugins", "RFE", "Config", "RFETire.ini");
        MockGameFixture.WriteText(weatherIni, "[GENERAL]\r\nEnablePlugin = true\r\nchamp weather=0\r\n");
        MockGameFixture.WriteText(tireIni, "[GENERAL]\r\nEnablePlugin = true\r\n");

        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        // rfeweather.ini must not be hashed, while RFETire.ini stays protected.
        Assert.DoesNotContain(build.Manifest.Entries, e =>
            string.Equals(e.RelativePath, "Plugins/RFE/Config/rfeweather.ini", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(build.Manifest.Entries, e =>
            string.Equals(e.RelativePath, "Plugins/RFE/Config/RFETire.ini", StringComparison.OrdinalIgnoreCase));

        // Simulate RFEWeather.dll rewriting rfeweather.ini at runtime on Dedicated Server launch
        MockGameFixture.WriteText(weatherIni, "[GENERAL]\r\nEnablePlugin = true\r\nchamp weather=4\r\nmulti weather=6\r\n");

        var gate = new IntegrityGateService();
        var passResult = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.True(passResult.Passed);
        Assert.Equal(VerificationBadgeState.Verified, passResult.BadgeState);

        // Unauthorized file in Plugins/RFE/Config/ must still be blocked
        var roguePath = Path.Combine(fixture.GameDir, "Plugins", "RFE", "Config", "rogue.dll");
        MockGameFixture.WriteText(roguePath, "rogue-payload");
        var failResult = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.False(failResult.Passed);
        Assert.Contains(failResult.Violations, v =>
            v.Kind == ViolationKind.UnauthorizedPluginFile &&
            string.Equals(v.RelativePath, "Plugins/RFE/Config/rogue.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WhitelistedDxvkD3d9Dll_PassesOnlyWhenSha256MatchesSignedManifest()
    {
        using var fixture = new MockGameFixture(includeDxvkD3d9: true);
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        var gate = new IntegrityGateService();

        // Matches signed manifest -> passes
        var passResult = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.True(passResult.Passed);
        Assert.Equal(VerificationBadgeState.Verified, passResult.BadgeState);

        // Tamper with d3d9.dll -> blocked with HashMismatch
        await File.WriteAllTextAsync(Path.Combine(fixture.GameDir, "d3d9.dll"), "modified-dxvk-d3d9");
        var failResult = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.False(failResult.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, failResult.BadgeState);
        Assert.Contains(failResult.Violations, v =>
            v.Kind == ViolationKind.HashMismatch &&
            string.Equals(v.RelativePath, "d3d9.dll", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RfeWeatherRealtimeIni_IsIgnoredByManifestAndIntegrityGate()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        Assert.Contains("Plugins/RFE/Scripts/Weather/realtime.ini", build.Manifest.Policy.IgnoredPluginRuntimeFiles!);

        // Simulate an external live-weather tool dropping realtime.ini after manifest signing
        MockGameFixture.WriteText(
            Path.Combine(fixture.GameDir, "Plugins", "RFE", "Scripts", "Weather", "realtime.ini"),
            "[WEATHER]\r\nRain=0.35\r\n");

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: false);

        Assert.True(result.Passed);
        Assert.Equal(VerificationBadgeState.Verified, result.BadgeState);
    }
}
