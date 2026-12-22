using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Rf1Launcher.Core.Companion;

namespace Rf1Launcher.CompanionApi.Services;

/// <summary>
/// Thread-safe in-memory store for single-use 60s TTL challenge nonces and active join-ticket sessions.
/// </summary>
public sealed class CompanionSessionStore
{
    private sealed class NonceRecord
    {
        public required string DriverName { get; init; }
        public required DateTimeOffset ExpiresUtc { get; init; }
        public bool Used { get; set; }
    }

    private sealed class TicketRecord
    {
        public object SyncRoot { get; } = new();
        public required string TicketId { get; init; }
        public required string DriverName { get; init; }
        public required DateTimeOffset ExpiresUtc { get; init; }
        public DateTimeOffset LastHeartbeatUtc { get; set; }
        public bool Revoked { get; set; }
        public string? RevocationReason { get; set; }
    }

    private readonly ConcurrentDictionary<string, NonceRecord> _nonces = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TicketRecord> _tickets = new(StringComparer.Ordinal);
    private readonly object _nonceLock = new();
    private readonly IOptionsMonitor<CompanionOptions> _options;

    public CompanionSessionStore(IOptionsMonitor<CompanionOptions> options)
    {
        _options = options;
    }

    public int ActiveDriverCount
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            PruneExpiredTickets(now);

            var opts = _options.CurrentValue;
            var staleThreshold = TimeSpan.FromSeconds(
                Math.Max(opts.HeartbeatTimeoutSeconds, Math.Max(1, opts.HeartbeatIntervalSeconds) * 3));

            var count = 0;
            foreach (var ticket in _tickets.Values)
            {
                lock (ticket.SyncRoot)
                {
                    if (!ticket.Revoked
                        && ticket.ExpiresUtc > now
                        && (now - ticket.LastHeartbeatUtc) <= staleThreshold)
                    {
                        count++;
                    }
                }
            }

            return count;
        }
    }

    public ChallengeResponse IssueChallenge(string driverName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driverName);

        var now = DateTimeOffset.UtcNow;
        PruneExpiredNonces(now);
        PruneExpiredTickets(now);

        var ttlSeconds = Math.Max(1, _options.CurrentValue.NonceTtlSeconds);
        var expiresUtc = now.AddSeconds(ttlSeconds);
        var nonce = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        lock (_nonceLock)
        {
            _nonces[nonce] = new NonceRecord
            {
                DriverName = driverName.Trim(),
                ExpiresUtc = expiresUtc,
                Used = false
            };
        }

        return new ChallengeResponse(nonce, expiresUtc);
    }

    public bool TryConsumeNonce(string nonce, string driverName, out string failureReason)
    {
        var now = DateTimeOffset.UtcNow;

        lock (_nonceLock)
        {
            if (!_nonces.TryGetValue(nonce, out var record))
            {
                failureReason = "Unknown or expired challenge nonce.";
                return false;
            }

            if (record.Used)
            {
                failureReason = "Challenge nonce has already been used.";
                return false;
            }

            if (record.ExpiresUtc <= now)
            {
                _nonces.TryRemove(nonce, out _);
                failureReason = "Challenge nonce has expired.";
                return false;
            }

            if (!string.Equals(record.DriverName, driverName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                failureReason = "Challenge nonce does not match driver name.";
                return false;
            }

            record.Used = true;
            failureReason = string.Empty;
            return true;
        }
    }

    public JoinTicketResponse CreateTicket(string driverName, string connectEndpoint, string joinPassword)
    {
        var now = DateTimeOffset.UtcNow;
        PruneExpiredTickets(now);

        var opts = _options.CurrentValue;
        var ticketId = Guid.NewGuid().ToString("D");
        var expiresUtc = now.AddMinutes(Math.Max(1, opts.TicketTtlMinutes));

        _tickets[ticketId] = new TicketRecord
        {
            TicketId = ticketId,
            DriverName = driverName.Trim(),
            ExpiresUtc = expiresUtc,
            LastHeartbeatUtc = now,
            Revoked = false
        };

        return new JoinTicketResponse(
            TicketId: ticketId,
            ConnectEndpoint: connectEndpoint,
            JoinPassword: joinPassword,
            HeartbeatIntervalSeconds: Math.Max(1, opts.HeartbeatIntervalSeconds),
            ExpiresUtc: expiresUtc);
    }

    public HeartbeatResponse ProcessHeartbeat(HeartbeatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TicketId) || !_tickets.TryGetValue(request.TicketId, out var ticket))
        {
            return new HeartbeatResponse(false, "Unknown ticketId.");
        }

        var now = DateTimeOffset.UtcNow;
        lock (ticket.SyncRoot)
        {
            if (ticket.Revoked)
            {
                return new HeartbeatResponse(false, ticket.RevocationReason ?? "Ticket has been revoked.");
            }

            if (ticket.ExpiresUtc <= now)
            {
                ticket.Revoked = true;
                ticket.RevocationReason = "Ticket has expired.";
                return new HeartbeatResponse(false, ticket.RevocationReason);
            }

            if (!request.LeaseActive)
            {
                ticket.Revoked = true;
                ticket.RevocationReason = "Session file lease is no longer active.";
                return new HeartbeatResponse(false, ticket.RevocationReason);
            }

            if (!request.Wow64Clean
                || (request.UnauthorizedModules?.Count ?? 0) > 0
                || (request.SuspiciousProcesses?.Count ?? 0) > 0)
            {
                ticket.Revoked = true;
                ticket.RevocationReason = (request.SuspiciousProcesses?.Count ?? 0) > 0
                    ? "Suspicious external process detected."
                    : "WOW64 runtime integrity check failed.";
                return new HeartbeatResponse(false, ticket.RevocationReason);
            }

            ticket.LastHeartbeatUtc = now;
            return new HeartbeatResponse(true, null);
        }
    }

    private void PruneExpiredNonces(DateTimeOffset now)
    {
        lock (_nonceLock)
        {
            foreach (var kvp in _nonces)
            {
                if (kvp.Value.ExpiresUtc <= now || kvp.Value.Used)
                {
                    _nonces.TryRemove(kvp.Key, out _);
                }
            }
        }
    }

    private void PruneExpiredTickets(DateTimeOffset now)
    {
        foreach (var kvp in _tickets)
        {
            var shouldRemove = false;
            lock (kvp.Value.SyncRoot)
            {
                if (kvp.Value.ExpiresUtc <= now
                    || (kvp.Value.Revoked && (now - kvp.Value.LastHeartbeatUtc) > TimeSpan.FromMinutes(10)))
                {
                    shouldRemove = true;
                }
            }

            if (shouldRemove)
            {
                _tickets.TryRemove(kvp.Key, out _);
            }
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
