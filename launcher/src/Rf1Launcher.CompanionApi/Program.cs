using Microsoft.Extensions.Options;
using Rf1Launcher.CompanionApi;
using Rf1Launcher.CompanionApi.Services;
using Rf1Launcher.Core.Companion;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<CompanionOptions>(options =>
{
    builder.Configuration.GetSection("Companion").Bind(options);
    builder.Configuration.Bind(options);
});

builder.Services.AddSingleton<ServerManifestService>();
builder.Services.AddSingleton<CompanionSessionStore>();
builder.Services.AddSingleton<RotatingPasswordService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RotatingPasswordService>());

var app = builder.Build();

app.MapGet("/", () => "Rf1Launcher.CompanionApi");

app.MapGet("/api/v1/status", async (
    ServerManifestService manifestService,
    CompanionSessionStore sessionStore,
    IOptionsMonitor<CompanionOptions> options,
    CancellationToken ct) =>
{
    var state = await manifestService.GetStateAsync(ct);
    var opts = options.CurrentValue;

    return Results.Ok(new CompanionStatusResponse(
        ManifestSha256: state.ManifestSha256,
        ServerIpPort: $"{opts.GameHost}:{opts.GamePort}",
        SessionState: state.IsVerified ? "Ready" : "Unverified",
        ActiveDrivers: sessionStore.ActiveDriverCount,
        ModId: state.ModId));
});

app.MapPost("/api/v1/challenge", (
    ChallengeRequest request,
    CompanionSessionStore sessionStore) =>
{
    if (string.IsNullOrWhiteSpace(request.DriverName))
    {
        return Results.BadRequest(new { error = "DriverName is required." });
    }

    var response = sessionStore.IssueChallenge(request.DriverName);
    return Results.Ok(response);
});

app.MapPost("/api/v1/join-ticket", async (
    JoinTicketRequest request,
    ServerManifestService manifestService,
    CompanionSessionStore sessionStore,
    RotatingPasswordService passwordService,
    IOptionsMonitor<CompanionOptions> options,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Nonce)
        || string.IsNullOrWhiteSpace(request.DriverName)
        || string.IsNullOrWhiteSpace(request.ManifestSha256))
    {
        return Results.BadRequest(new { error = "Nonce, DriverName, and ManifestSha256 are required." });
    }

    if (!sessionStore.TryConsumeNonce(request.Nonce, request.DriverName, out var nonceFailure))
    {
        return Results.Json(new { error = nonceFailure }, statusCode: StatusCodes.Status401Unauthorized);
    }

    var serverState = await manifestService.GetStateAsync(ct);
    if (!serverState.IsVerified)
    {
        return Results.Json(
            new { error = serverState.FailureReason ?? "Server manifest is not verified." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    if (!string.Equals(
            request.ManifestSha256.Trim(),
            serverState.ManifestSha256,
            StringComparison.OrdinalIgnoreCase))
    {
        return Results.Json(
            new { error = "Manifest SHA-256 does not match the server's verified manifest." },
            statusCode: StatusCodes.Status403Forbidden);
    }

    if (!request.LeaseActive || request.VerifiedFileCount <= 0)
    {
        return Results.Json(
            new { error = "Client integrity lease must be active with verified files." },
            statusCode: StatusCodes.Status403Forbidden);
    }

    if (request.PeLargeAddressAware && !serverState.AllowLargeAddressAware)
    {
        return Results.Json(
            new { error = "LargeAddressAware executable is disallowed by the server's manifest policy." },
            statusCode: StatusCodes.Status403Forbidden);
    }

    var opts = options.CurrentValue;
    var endpoint = $"{opts.GameHost}:{opts.GamePort}";
    var ticket = sessionStore.CreateTicket(request.DriverName, endpoint, passwordService.CurrentPassword, request.RfeMismatches);
    return Results.Ok(ticket);
});

app.MapPost("/api/v1/heartbeat", (
    HeartbeatRequest request,
    CompanionSessionStore sessionStore) =>
{
    var response = sessionStore.ProcessHeartbeat(request);
    return Results.Ok(response);
});

app.MapGet("/api/v1/admin/alerts", (CompanionSessionStore sessionStore) =>
{
    return Results.Ok(sessionStore.GetAdminAlerts());
});

app.Run();

public partial class Program { }
