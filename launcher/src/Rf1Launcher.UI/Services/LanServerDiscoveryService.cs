using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rf1Launcher.UI.Services;

public sealed record DiscoveredLanServer(
    string Host,
    int QueryPort,
    string ModName,
    string NetworkLabel,
    long LatencyMs,
    bool HasCompanion)
{
    public string PingText => $"{LatencyMs} ms";
}

/// <summary>
/// Scans active LAN &amp; virtual LAN (Radmin VPN / Hamachi / Ethernet / Wi-Fi) peers
/// discovered from local interfaces and the Windows ARP table for live rFactor servers
/// (via built-in Companion API on port 5099 or rFactor Dedicated TCP HTTP on port 34447).
/// </summary>
public sealed partial class LanServerDiscoveryService
{
    [GeneratedRegex(@"\b(?<ip>(?:\d{1,3}\.){3}\d{1,3})\b", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4Regex();

    private static readonly HttpClient ProbeHttp = new()
    {
        Timeout = TimeSpan.FromMilliseconds(900)
    };

    public async Task<IReadOnlyList<DiscoveredLanServer>> ScanAsync(
        IEnumerable<string>? extraCandidateHosts = null,
        CancellationToken ct = default)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "127.0.0.1"
        };

        if (extraCandidateHosts is not null)
        {
            foreach (var h in extraCandidateHosts)
            {
                if (!string.IsNullOrWhiteSpace(h))
                {
                    candidates.Add(h.Trim());
                }
            }
        }

        foreach (var ip in GetLocalLanIps())
        {
            candidates.Add(ip);
        }

        foreach (var ip in await GetArpPeerIpsAsync(ct).ConfigureAwait(false))
        {
            candidates.Add(ip);
        }

        using var semaphore = new SemaphoreSlim(24);
        var tasks = candidates.Select(async host =>
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await ProbeCandidateAsync(host, ct).ConfigureAwait(false);
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results
            .Where(r => r is not null)
            .Select(r => r!)
            .OrderBy(r => r.LatencyMs)
            .ThenBy(r => r.Host, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<DiscoveredLanServer?> ProbeCandidateAsync(string host, CancellationToken ct)
    {
        // 1. Check launcher built-in Companion API (port 5099) first — gives Mod ID & exact port.
        var sw = Stopwatch.StartNew();
        try
        {
            using var resp = await ProbeHttp.GetAsync($"http://{host}:5099/api/v1/status", ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                sw.Stop();
                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var modName = "F1_Challenge";
                var queryPort = 34297;

                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("modId", out var modProp) && !string.IsNullOrWhiteSpace(modProp.GetString()))
                    {
                        modName = modProp.GetString()!;
                    }
                    if (root.TryGetProperty("serverIpPort", out var epProp))
                    {
                        var ep = epProp.GetString() ?? string.Empty;
                        var colon = ep.LastIndexOf(':');
                        if (colon > 0 && int.TryParse(ep[(colon + 1)..], out var p) && p is >= 1 and <= 65535)
                        {
                            queryPort = p >= 34397 ? p - 100 : p;
                        }
                    }
                }
                catch
                {
                    // Fallback to defaults if JSON differs
                }

                return new DiscoveredLanServer(
                    Host: host,
                    QueryPort: queryPort,
                    ModName: modName,
                    NetworkLabel: ClassifyNetwork(host),
                    LatencyMs: Math.Max(1, sw.ElapsedMilliseconds),
                    HasCompanion: true);
            }
        }
        catch
        {
            // Fall through to direct rFactor Dedicated TCP port probe
        }

        // 2. Fallback: Check rFactor Dedicated Server's default TCP HTTP listener (port 34447).
        sw.Restart();
        try
        {
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(650);
            await tcp.ConnectAsync(host, 34447, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            return new DiscoveredLanServer(
                Host: host,
                QueryPort: 34297,
                ModName: "rFactor Dedicated",
                NetworkLabel: ClassifyNetwork(host),
                LatencyMs: Math.Max(1, sw.ElapsedMilliseconds),
                HasCompanion: false);
        }
        catch
        {
            return null;
        }
    }

    private static string ClassifyNetwork(string host)
    {
        if (host == "127.0.0.1")
        {
            return "Bu PC";
        }

        if (host.StartsWith("26.", StringComparison.Ordinal))
        {
            return "Radmin VPN";
        }

        if (host.StartsWith("25.", StringComparison.Ordinal))
        {
            return "Hamachi";
        }

        return "LAN";
    }

    private static IEnumerable<string> GetLocalLanIps()
    {
        var list = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var ip = ua.Address.ToString();
                        if (IsUsableLanIpv4(ip))
                        {
                            list.Add(ip);
                        }
                    }
                }
            }
        }
        catch
        {
            // Non-fatal
        }

        return list;
    }

    private static async Task<IReadOnlyList<string>> GetArpPeerIpsAsync(CancellationToken ct)
    {
        var peers = new List<string>();
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo("arp", "-a")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            proc.Start();
            var output = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            foreach (var line in output.Split('\n'))
            {
                if (line.Contains("Interface:", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("Arabirim:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var m = Ipv4Regex().Match(line);
                if (!m.Success)
                {
                    continue;
                }

                var ip = m.Groups["ip"].Value;
                if (IsUsableLanIpv4(ip))
                {
                    peers.Add(ip);
                }
            }
        }
        catch
        {
            // Non-fatal
        }

        return peers;
    }

    private static bool IsUsableLanIpv4(string ip)
    {
        if (!IPAddress.TryParse(ip, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = parsed.GetAddressBytes();
        if (b[0] is 0 or 127 or >= 224)
        {
            return false;
        }

        if (b[3] is 0 or 255)
        {
            return false;
        }

        // Private LAN (10.x, 172.16-31.x, 192.168.x) + Virtual LAN (Radmin 26.x, Hamachi 25.x)
        return b[0] == 10 ||
               b[0] == 26 ||
               b[0] == 25 ||
               (b[0] == 192 && b[1] == 168) ||
               (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
    }
}
