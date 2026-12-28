using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class IntegritySessionLeaseTests
{
    [Fact]
    public async Task ActiveLease_BlocksWriteOverwriteTruncateDelete_AllowsConcurrentRead_AndReleasesOnDispose()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        await fixture.BuildAndSignManifestAsync();

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: true);

        Assert.True(result.Passed);
        Assert.NotNull(result.Lease);

        var targetPath = Path.Combine(fixture.GameDir, "GameData", "Vehicles", "F1_2002", "Williams", "FW24.hdv");

        using (var lease = result.Lease!)
        {
            Assert.True(lease.IsActive);
            Assert.True(lease.LockedFileCount > 0);

            // Concurrent read is allowed (rFactor.exe needs to read its files)
            using (var readStream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.True(readStream.Length > 0);
            }

            // Write, overwrite, truncate, and delete must all fail with IOException
            Assert.Throws<IOException>(() =>
                new FileStream(targetPath, FileMode.Open, FileAccess.Write, FileShare.Read));

            Assert.Throws<IOException>(() =>
                new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None));

            Assert.Throws<IOException>(() =>
                new FileStream(targetPath, FileMode.Truncate, FileAccess.Write, FileShare.Read));

            Assert.Throws<IOException>(() => File.Delete(targetPath));
        }

        // After Dispose(), all locks are released
        Assert.False(result.Lease.IsActive);
        Assert.Equal(0, result.Lease.LockedFileCount);

        using (var writeStream = new FileStream(targetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(writeStream.CanWrite);
        }

        File.Delete(targetPath);
        Assert.False(File.Exists(targetPath));
    }

    [Fact]
    public async Task FailedVerificationMidScan_LeaksZeroLocks()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        // Pick the last entry in sorted manifest order so earlier entries are locked first, then fail on the last entry.
        var lastEntry = build.Manifest.Entries[^1];
        var firstEntry = build.Manifest.Entries[0];

        var lastPath = Path.Combine(fixture.GameDir, lastEntry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var firstPath = Path.Combine(fixture.GameDir, firstEntry.RelativePath.Replace('/', Path.DirectorySeparatorChar));

        await File.AppendAllTextAsync(lastPath, "corrupt-last-entry");

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            fixture.GameDir,
            fixture.KeyPair.PublicKey,
            fixture.VaultDir,
            acquireLocks: true);

        Assert.False(result.Passed);
        Assert.Equal(VerificationBadgeState.Mismatch, result.BadgeState);
        Assert.Null(result.Lease);

        // Verify zero locks leaked on earlier entries (exclusive ReadWrite + delete must succeed)
        using (var exclusive = new FileStream(firstPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(exclusive.CanWrite);
        }
        File.Delete(firstPath);
        Assert.False(File.Exists(firstPath));
    }
}
