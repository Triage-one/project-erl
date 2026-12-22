using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class CompanionApiIntegrationTests
{
    private static WebApplicationFactory<Program> CreateFactory(MockGameFixture fixture)
    {
        var pubKeyBase64 = Convert.ToBase64String(fixture.KeyPair.PublicKey);

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GameDir"] = fixture.GameDir,
                    ["VaultDir"] = fixture.VaultDir,
                    ["GameHost"] = "127.0.0.1",
                    ["GamePort"] = "34297",
                    ["ServerProfile"] = "TestDriver",
                    ["RotatePasswordMinutes"] = "15",
                    ["TrustedPublicKeyBase64"] = pubKeyBase64
                });
            });
        });
    }

    [Fact]
    public async Task Challenge_JoinTicket_Heartbeat_HappyPath_And_RejectsReplayedNonceOrMismatchedManifest()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        using var factory = CreateFactory(fixture);
        using var client = factory.CreateClient();

        // 1. GET /api/v1/status
        var statusResp = await client.GetAsync("/api/v1/status");
        Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
        var status = await statusResp.Content.ReadFromJsonAsync<CompanionStatusResponse>();
        Assert.NotNull(status);
        Assert.Equal(build.ManifestSha256, status!.ManifestSha256);

        // 2. POST /api/v1/challenge -> single-use nonce
        var challengeResp = await client.PostAsJsonAsync(
            "/api/v1/challenge",
            new ChallengeRequest("TestDriver", "2.0.0"));
        Assert.Equal(HttpStatusCode.OK, challengeResp.StatusCode);
        var challenge = await challengeResp.Content.ReadFromJsonAsync<ChallengeResponse>();
        Assert.NotNull(challenge);
        Assert.False(string.IsNullOrWhiteSpace(challenge!.Nonce));

        // 3. POST /api/v1/join-ticket with mismatched manifest -> rejected (4xx)
        var mismatchResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge.Nonce,
                DriverName: "TestDriver",
                ManifestSha256: new string('0', 64),
                PeLargeAddressAware: false,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true));
        Assert.False(mismatchResp.IsSuccessStatusCode);

        // Request a fresh nonce for happy path
        var challenge2Resp = await client.PostAsJsonAsync(
            "/api/v1/challenge",
            new ChallengeRequest("TestDriver", "2.0.0"));
        challenge2Resp.EnsureSuccessStatusCode();
        var challenge2 = (await challenge2Resp.Content.ReadFromJsonAsync<ChallengeResponse>())!;

        // 4. POST /api/v1/join-ticket with valid nonce & matching manifest -> 200 OK
        var ticketResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge2.Nonce,
                DriverName: "TestDriver",
                ManifestSha256: build.ManifestSha256,
                PeLargeAddressAware: false,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true));
        Assert.Equal(HttpStatusCode.OK, ticketResp.StatusCode);
        var ticket = await ticketResp.Content.ReadFromJsonAsync<JoinTicketResponse>();
        Assert.NotNull(ticket);
        Assert.False(string.IsNullOrWhiteSpace(ticket!.TicketId));
        Assert.False(string.IsNullOrWhiteSpace(ticket.JoinPassword));

        // 5. Replaying the same nonce must be rejected (4xx)
        var replayResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge2.Nonce,
                DriverName: "TestDriver",
                ManifestSha256: build.ManifestSha256,
                PeLargeAddressAware: false,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true));
        Assert.False(replayResp.IsSuccessStatusCode);

        // 6. POST /api/v1/heartbeat clean -> Continue = true
        var hbOkResp = await client.PostAsJsonAsync(
            "/api/v1/heartbeat",
            new HeartbeatRequest(
                TicketId: ticket.TicketId,
                LeaseActive: true,
                Wow64Clean: true,
                UnauthorizedModules: Array.Empty<string>(),
                SuspiciousProcesses: Array.Empty<string>()));
        Assert.Equal(HttpStatusCode.OK, hbOkResp.StatusCode);
        var hbOk = await hbOkResp.Content.ReadFromJsonAsync<HeartbeatResponse>();
        Assert.NotNull(hbOk);
        Assert.True(hbOk!.Continue);

        // 7. POST /api/v1/heartbeat with !Wow64Clean -> revokes ticket (Continue = false)
        var hbBadResp = await client.PostAsJsonAsync(
            "/api/v1/heartbeat",
            new HeartbeatRequest(
                TicketId: ticket.TicketId,
                LeaseActive: true,
                Wow64Clean: false,
                UnauthorizedModules: [@"C:\Temp\evil.dll"],
                SuspiciousProcesses: Array.Empty<string>()));
        Assert.Equal(HttpStatusCode.OK, hbBadResp.StatusCode);
        var hbBad = await hbBadResp.Content.ReadFromJsonAsync<HeartbeatResponse>();
        Assert.NotNull(hbBad);
        Assert.False(hbBad!.Continue);
    }

    [Fact]
    public async Task Heartbeat_WithSuspiciousProcesses_RevokesTicketEvenWhenWow64Clean()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        using var factory = CreateFactory(fixture);
        using var client = factory.CreateClient();

        var challengeResp = await client.PostAsJsonAsync(
            "/api/v1/challenge",
            new ChallengeRequest("TestDriver", "2.0.0"));
        challengeResp.EnsureSuccessStatusCode();
        var challenge = (await challengeResp.Content.ReadFromJsonAsync<ChallengeResponse>())!;

        var ticketResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge.Nonce,
                DriverName: "TestDriver",
                ManifestSha256: build.ManifestSha256,
                PeLargeAddressAware: false,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true));
        ticketResp.EnsureSuccessStatusCode();
        var ticket = (await ticketResp.Content.ReadFromJsonAsync<JoinTicketResponse>())!;

        // Report a suspicious external process while Wow64Clean = true and LeaseActive = true
        var hbSuspiciousResp = await client.PostAsJsonAsync(
            "/api/v1/heartbeat",
            new HeartbeatRequest(
                TicketId: ticket.TicketId,
                LeaseActive: true,
                Wow64Clean: true,
                UnauthorizedModules: Array.Empty<string>(),
                SuspiciousProcesses: ["cheatengine-x86_64.exe"]));
        Assert.Equal(HttpStatusCode.OK, hbSuspiciousResp.StatusCode);
        var hbSuspicious = await hbSuspiciousResp.Content.ReadFromJsonAsync<HeartbeatResponse>();
        Assert.NotNull(hbSuspicious);
        Assert.False(hbSuspicious!.Continue);
        Assert.Contains("Suspicious", hbSuspicious.Reason, StringComparison.OrdinalIgnoreCase);

        // Subsequent clean heartbeat must remain revoked
        var hbFollowUpResp = await client.PostAsJsonAsync(
            "/api/v1/heartbeat",
            new HeartbeatRequest(
                TicketId: ticket.TicketId,
                LeaseActive: true,
                Wow64Clean: true,
                UnauthorizedModules: Array.Empty<string>(),
                SuspiciousProcesses: Array.Empty<string>()));
        var hbFollowUp = await hbFollowUpResp.Content.ReadFromJsonAsync<HeartbeatResponse>();
        Assert.NotNull(hbFollowUp);
        Assert.False(hbFollowUp!.Continue);
    }

    [Fact]
    public async Task JoinTicket_RejectsPeLargeAddressAware_WhenManifestPolicyDisallowsIt()
    {
        using var fixture = new MockGameFixture(largeAddressAware: false);
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync(allowLargeAddressAware: false);

        using var factory = CreateFactory(fixture);
        using var client = factory.CreateClient();

        var challengeResp = await client.PostAsJsonAsync(
            "/api/v1/challenge",
            new ChallengeRequest("TestDriver", "2.0.0"));
        challengeResp.EnsureSuccessStatusCode();
        var challenge = (await challengeResp.Content.ReadFromJsonAsync<ChallengeResponse>())!;

        var rejectedResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge.Nonce,
                DriverName: "TestDriver",
                ManifestSha256: build.ManifestSha256,
                PeLargeAddressAware: true,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true));

        Assert.Equal(HttpStatusCode.Forbidden, rejectedResp.StatusCode);
        var body = await rejectedResp.Content.ReadAsStringAsync();
        Assert.Contains("LargeAddressAware", body, StringComparison.OrdinalIgnoreCase);
    }
}
