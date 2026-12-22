using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Auditing;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class SessionAuditorTests
{
    [Fact]
    public async Task FinalizeAndWriteAuditAsync_HashesNewVcrReplays_AndLeavesUserDataPlrUntouched()
    {
        using var fixture = new MockGameFixture();
        var plrPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        var plrContentBefore = await File.ReadAllTextAsync(plrPath);
        var plrTimestampBefore = File.GetLastWriteTimeUtc(plrPath);

        // Pre-existing replay that should NOT be flagged as newly created
        var oldReplayPath = Path.Combine(fixture.GameDir, "ReplayFridge", "Replays", "old_practice.Vcr");
        MockGameFixture.WriteText(oldReplayPath, "old-replay-bytes");

        var auditor = new SessionAuditor();
        var snapshot = auditor.SnapshotReplays(fixture.GameDir);

        // Simulate new replay created during the session
        var newReplayPath = Path.Combine(fixture.GameDir, "ReplayFridge", "Replays", "Melbourne_Race.Vcr");
        var newReplayBytes = Encoding.UTF8.GetBytes("new-vcr-replay-data-2002");
        await File.WriteAllBytesAsync(newReplayPath, newReplayBytes);
        var expectedSha = Convert.ToHexString(SHA256.HashData(newReplayBytes)).ToLowerInvariant();

        var started = DateTimeOffset.UtcNow.AddMinutes(-5);
        var ended = DateTimeOffset.UtcNow;

        var (auditPath, record) = await auditor.FinalizeAndWriteAuditAsync(
            gameDir: fixture.GameDir,
            auditDir: fixture.AuditDir,
            sessionId: "abcdef1234567890",
            driverProfile: "TestDriver",
            startedUtc: started,
            endedUtc: ended,
            mode: "CompanionMultiplayer",
            manifestSha256: "deadbeef",
            integrityGatePassed: true,
            wow64MonitorClean: true,
            violations: Array.Empty<string>(),
            preSessionSnapshot: snapshot,
            rawCommandLine: "+profile \"TestDriver\" +connect 127.0.0.1:34297 +password \"SuperSecretJoinPass\"");

        Assert.True(File.Exists(auditPath));
        Assert.NotNull(record.CommandLineRedacted);
        Assert.DoesNotContain("SuperSecretJoinPass", record.CommandLineRedacted);
        Assert.Contains("\"<redacted>\"", record.CommandLineRedacted);

        var replay = Assert.Single(record.Replays);
        Assert.Equal("ReplayFridge/Replays/Melbourne_Race.Vcr", replay.RelativePath);
        Assert.Equal(expectedSha, replay.Sha256);
        Assert.Equal(newReplayBytes.LongLength, replay.SizeBytes);

        // Verify JSON persisted cleanly
        var json = await File.ReadAllTextAsync(auditPath);
        var deserialized = JsonSerializer.Deserialize<SessionAuditRecord>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        Assert.NotNull(deserialized);
        Assert.Single(deserialized!.Replays);

        // Verify UserData/<Player>/*.plr was left completely untouched
        Assert.Equal(plrContentBefore, await File.ReadAllTextAsync(plrPath));
        Assert.Equal(plrTimestampBefore, File.GetLastWriteTimeUtc(plrPath));
    }
}
