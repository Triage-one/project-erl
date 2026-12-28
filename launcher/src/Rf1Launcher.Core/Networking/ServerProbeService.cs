using System.Diagnostics;
using System.Net.Sockets;

namespace Rf1Launcher.Core.Networking;

/// <summary>
/// Result of probing a remote rFactor server endpoint.
/// </summary>
public sealed record ServerProbeResult(
    string Host,
    int Port,
    bool TcpReachable,
    long? LatencyMs,
    string? Error,
    int? RespondedPort = null,
    string? Protocol = null);

/// <summary>
/// Checks TCP reachability and round-trip connect latency for rFactor server endpoints.
/// </summary>
public sealed class ServerProbeService
{
    /// <summary>
    /// Default offset between rFactor 1's UDP Query Port (34297) and TCP Simulation Port (34397).
    /// </summary>
    public const int DefaultSimulationPortOffset = 100;

    public async Task<ServerProbeResult> ProbeAsync(
        string host,
        int port,
        int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        var sw = Stopwatch.StartNew();
        using var tcp = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        try
        {
            await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();
            return new ServerProbeResult(
                host,
                port,
                TcpReachable: true,
                sw.ElapsedMilliseconds,
                Error: null,
                RespondedPort: port,
                Protocol: "TCP");
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ServerProbeResult(
                host,
                port,
                TcpReachable: false,
                LatencyMs: null,
                Error: ex.Message,
                RespondedPort: null,
                Protocol: null);
        }
    }

    /// <summary>
    /// Probes an rFactor 1 server entered by its join port (typically the UDP Query Port <c>34297</c>).
    /// Tests TCP on <paramref name="port"/> AND in parallel on the paired rFactor TCP Simulation Port
    /// (<c>port + 100</c>, e.g. <c>34397</c>), returning as soon as either responds while preserving
    /// the original <paramref name="port"/> for <c>+connect</c>.
    /// </summary>
    public async Task<ServerProbeResult> ProbeRfactorServerAsync(
        string host,
        int port,
        int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        var simPort = port + DefaultSimulationPortOffset;
        if (simPort > 65535 || simPort == port)
        {
            return await ProbeAsync(host, port, timeoutMs, ct).ConfigureAwait(false);
        }

        using var sharedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var directTask = ProbeAsync(host, port, timeoutMs, sharedCts.Token);
        var simTask = ProbeAsync(host, simPort, timeoutMs, sharedCts.Token);

        var firstCompleted = await Task.WhenAny(directTask, simTask).ConfigureAwait(false);
        var firstResult = await firstCompleted.ConfigureAwait(false);
        if (firstResult.TcpReachable)
        {
            sharedCts.Cancel();
            var isFallback = firstResult.Port == simPort;
            return new ServerProbeResult(
                Host: host,
                Port: port,
                TcpReachable: true,
                LatencyMs: firstResult.LatencyMs,
                Error: null,
                RespondedPort: firstResult.Port,
                Protocol: isFallback ? "TCP (Simulation Port)" : "TCP");
        }

        var secondTask = firstCompleted == directTask ? simTask : directTask;
        var secondResult = await secondTask.ConfigureAwait(false);
        if (secondResult.TcpReachable)
        {
            var isFallback = secondResult.Port == simPort;
            return new ServerProbeResult(
                Host: host,
                Port: port,
                TcpReachable: true,
                LatencyMs: secondResult.LatencyMs,
                Error: null,
                RespondedPort: secondResult.Port,
                Protocol: isFallback ? "TCP (Simulation Port)" : "TCP");
        }

        var directErr = (await directTask.ConfigureAwait(false)).Error;
        var simErr = (await simTask.ConfigureAwait(false)).Error;
        var combinedError = string.Equals(directErr, simErr, StringComparison.Ordinal)
            ? $"TCP :{port} / :{simPort}: {directErr}"
            : $"TCP :{port} ({directErr}); :{simPort} ({simErr})";

        return new ServerProbeResult(
            Host: host,
            Port: port,
            TcpReachable: false,
            LatencyMs: null,
            Error: combinedError,
            RespondedPort: null,
            Protocol: null);
    }
}
