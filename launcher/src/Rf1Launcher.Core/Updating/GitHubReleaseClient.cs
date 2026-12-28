using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rf1Launcher.Core.Updating;

/// <summary>
/// Transfer metrics returned after downloading a file with optional HTTP Range resume.
/// </summary>
public sealed record DownloadTransferResult(
    long NetworkBytesTransferred,
    long FinalFileSize,
    bool ResumedFromPartial);

/// <summary>
/// Structured outcome of querying GitHub Releases API for a single repository.
/// </summary>
public sealed record GitHubReleaseFetchResult(
    UpdateCheckStatus Status,
    GitHubReleaseInfo? Release,
    string Message,
    bool IsDryRun = false,
    bool IsNotModifiedCacheHit = false);

/// <summary>
/// Lightweight client for GitHub Releases (/repos/{owner}/{repo}/releases/latest)
/// with offline/timeout resilience, ETag (If-None-Match / 304 Not Modified) caching,
/// rate-limit header parsing, streaming download progress with HTTP Range resume,
/// speed/ETA calculation, exponential backoff retries, and dry-run/mock support.
/// </summary>
public sealed class GitHubReleaseClient : IDisposable
{
    public const string DefaultUserAgent = "Rf1Launcher/4.0";
    public const string GitHubAcceptHeader = "application/vnd.github+json";

    private sealed record CachedReleaseEntry(string ETag, GitHubReleaseInfo Release);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Func<string, string, GitHubReleaseInfo?>? _dryRunReleaseFactory;
    private readonly ConcurrentDictionary<string, CachedReleaseEntry> _etagCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _apiTimeout;

    public bool IsDryRun { get; set; }

    /// <summary>
    /// Per-read stall timeout for large streaming downloads so multi-GB files never fail
    /// on a fixed whole-request timeout while stalled connections still retry cleanly.
    /// </summary>
    public TimeSpan DownloadStallTimeout { get; set; } = TimeSpan.FromSeconds(60);

    public GitHubReleaseClient(
        HttpClient? httpClient = null,
        bool isDryRun = false,
        Func<string, string, GitHubReleaseInfo?>? dryRunReleaseFactory = null)
    {
        _apiTimeout = TimeSpan.FromSeconds(15);
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            _ownsHttpClient = true;
        }

        IsDryRun = isDryRun;
        _dryRunReleaseFactory = dryRunReleaseFactory;
    }

    public GitHubReleaseClient(
        HttpMessageHandler handler,
        bool isDryRun = false,
        Func<string, string, GitHubReleaseInfo?>? dryRunReleaseFactory = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _apiTimeout = timeout ?? TimeSpan.FromSeconds(15);
        _httpClient = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _ownsHttpClient = true;
        IsDryRun = isDryRun;
        _dryRunReleaseFactory = dryRunReleaseFactory;
    }

    /// <summary>
    /// Fetches the latest release for a single GitHub repository ({owner}/{repo}).
    /// Never throws on network loss, timeout, rate limit, 404, or malformed JSON.
    /// </summary>
    public async Task<GitHubReleaseFetchResult> GetLatestReleaseAsync(
        string owner,
        string repo,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
        {
            return new GitHubReleaseFetchResult(
                UpdateCheckStatus.Error,
                null,
                "GitHub repository owner and name must be configured.");
        }

        var cleanOwner = owner.Trim();
        var cleanRepo = repo.Trim();

        if (IsDryRun)
        {
            var mockRelease = _dryRunReleaseFactory?.Invoke(cleanOwner, cleanRepo)
                ?? CreateDefaultDryRunRelease(cleanOwner, cleanRepo);
            return new GitHubReleaseFetchResult(
                UpdateCheckStatus.UpdateAvailable,
                mockRelease,
                $"Dry-run simulated release {mockRelease.TagName} for {cleanOwner}/{cleanRepo}.",
                IsDryRun: true);
        }

        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(cleanOwner)}/{Uri.EscapeDataString(cleanRepo)}/releases/latest";
        var cacheKey = $"{cleanOwner}/{cleanRepo}";

        try
        {
            using var apiTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            apiTimeoutCts.CancelAfter(_apiTimeout);
            var reqCt = apiTimeoutCts.Token;

            using var request = CreateGitHubApiRequest(HttpMethod.Get, url);
            if (_etagCache.TryGetValue(cacheKey, out var cached) && !string.IsNullOrWhiteSpace(cached.ETag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", cached.ETag);
            }

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, reqCt);

            var rateRemaining = TryParseIntHeader(response.Headers, "X-RateLimit-Remaining");
            var rateResetUtc = TryParseUnixTimestampHeader(response.Headers, "X-RateLimit-Reset");

            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
            {
                var refreshed = cached.Release with
                {
                    RateLimitRemaining = rateRemaining ?? cached.Release.RateLimitRemaining,
                    RateLimitResetUtc = rateResetUtc ?? cached.Release.RateLimitResetUtc
                };
                _etagCache[cacheKey] = cached with { Release = refreshed };

                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.UpdateAvailable,
                    refreshed,
                    $"Release {refreshed.TagName} unchanged (HTTP 304 Not Modified).",
                    IsDryRun: false,
                    IsNotModifiedCacheHit: true);
            }

            if (IsRateLimitedResponse(response, rateRemaining))
            {
                var resetText = rateResetUtc.HasValue
                    ? $" Resets at {rateResetUtc.Value:yyyy-MM-dd HH:mm:ss} UTC."
                    : string.Empty;
                var info = new GitHubReleaseInfo(
                    TagName: string.Empty,
                    Version: string.Empty,
                    Name: string.Empty,
                    Body: string.Empty,
                    HtmlUrl: string.Empty,
                    PublishedAt: null,
                    Assets: Array.Empty<GitHubReleaseAsset>(),
                    RateLimitRemaining: rateRemaining ?? 0,
                    RateLimitResetUtc: rateResetUtc);

                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.RateLimited,
                    info,
                    $"GitHub API rate limit exceeded (HTTP {(int)response.StatusCode}).{resetText}");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.Error,
                    null,
                    $"GitHub repository or release not found (HTTP 404) for {cleanOwner}/{cleanRepo}.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.Error,
                    null,
                    $"GitHub API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) for {cleanOwner}/{cleanRepo}.");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.Error,
                    null,
                    $"GitHub API returned an empty response for {cleanOwner}/{cleanRepo}.");
            }

            GitHubReleaseDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<GitHubReleaseDto>(json);
            }
            catch (JsonException ex)
            {
                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.Error,
                    null,
                    $"Malformed GitHub Release JSON for {cleanOwner}/{cleanRepo}: {ex.Message}");
            }

            if (dto is null || string.IsNullOrWhiteSpace(dto.TagName))
            {
                return new GitHubReleaseFetchResult(
                    UpdateCheckStatus.Error,
                    null,
                    $"GitHub Release JSON for {cleanOwner}/{cleanRepo} is missing 'tag_name'.");
            }

            var assets = (dto.Assets ?? [])
                .Where(a => !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl))
                .Select(a => new GitHubReleaseAsset(
                    Name: a.Name!.Trim(),
                    Size: Math.Max(0, a.Size),
                    BrowserDownloadUrl: a.BrowserDownloadUrl!.Trim(),
                    Digest: string.IsNullOrWhiteSpace(a.Digest) ? null : a.Digest.Trim()))
                .ToList();

            var normalizedVersion = SemanticVersion.TryParse(dto.TagName, out var parsed) && parsed is not null
                ? parsed.NormalizedString
                : dto.TagName.Trim().TrimStart('v', 'V');

            var release = new GitHubReleaseInfo(
                TagName: dto.TagName.Trim(),
                Version: normalizedVersion,
                Name: string.IsNullOrWhiteSpace(dto.Name) ? dto.TagName.Trim() : dto.Name.Trim(),
                Body: dto.Body ?? string.Empty,
                HtmlUrl: dto.HtmlUrl ?? string.Empty,
                PublishedAt: dto.PublishedAt,
                Assets: assets,
                RateLimitRemaining: rateRemaining,
                RateLimitResetUtc: rateResetUtc);

            var etag = response.Headers.ETag?.ToString();
            if (string.IsNullOrWhiteSpace(etag) && response.Headers.TryGetValues("ETag", out var etagValues))
            {
                etag = etagValues.FirstOrDefault();
            }
            if (!string.IsNullOrWhiteSpace(etag))
            {
                _etagCache[cacheKey] = new CachedReleaseEntry(etag.Trim(), release);
            }

            return new GitHubReleaseFetchResult(
                UpdateCheckStatus.UpdateAvailable,
                release,
                $"Fetched release {release.TagName} for {cleanOwner}/{cleanRepo}.");
        }
        catch (HttpRequestException ex)
        {
            return new GitHubReleaseFetchResult(
                UpdateCheckStatus.Offline,
                null,
                $"Offline or network unreachable while checking {cleanOwner}/{cleanRepo}: {ex.Message}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new GitHubReleaseFetchResult(
                UpdateCheckStatus.Offline,
                null,
                $"Request timed out while checking {cleanOwner}/{cleanRepo}.");
        }
    }

    /// <summary>
    /// Downloads a file to <paramref name="destinationPath"/> with streaming progress, HTTP Range resume
    /// across transient failures, speed/ETA telemetry, and exponential backoff retries.
    /// Cleans up partial files if cancelled or if all retries fail.
    /// </summary>
    public async Task DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<UpdateProgress>? progress = null,
        int maxRetries = 3,
        TimeSpan? initialBackoff = null,
        string? displayFileName = null,
        int fileIndex = 0,
        int totalFiles = 1,
        CancellationToken ct = default)
    {
        _ = await DownloadFileWithResultAsync(
            url,
            destinationPath,
            progress,
            maxRetries,
            initialBackoff,
            displayFileName,
            fileIndex,
            totalFiles,
            ct);
    }

    /// <summary>
    /// Downloads a file to <paramref name="destinationPath"/> with HTTP Range resume and returns
    /// exact network transfer metrics.
    /// </summary>
    public async Task<DownloadTransferResult> DownloadFileWithResultAsync(
        string url,
        string destinationPath,
        IProgress<UpdateProgress>? progress = null,
        int maxRetries = 3,
        TimeSpan? initialBackoff = null,
        string? displayFileName = null,
        int fileIndex = 0,
        int totalFiles = 1,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (maxRetries < 0) throw new ArgumentOutOfRangeException(nameof(maxRetries));

        if (!IsAllowedDownloadUri(url, out var uri))
        {
            throw new InvalidOperationException($"Blocked unsafe download URL '{url}'. Only HTTPS URLs are permitted.");
        }

        var fullDest = Path.GetFullPath(destinationPath);
        var destDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        var fileName = string.IsNullOrWhiteSpace(displayFileName) ? Path.GetFileName(fullDest) : displayFileName;
        var baseDelay = initialBackoff ?? TimeSpan.FromMilliseconds(400);
        var partPath = $"{fullDest}.part";
        Exception? lastException = null;
        long cumulativeNetworkBytes = 0;
        var resumedAnyAttempt = false;
        var transferClock = Stopwatch.StartNew();

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                long existingPartBytes = 0;
                if (File.Exists(partPath))
                {
                    existingPartBytes = new FileInfo(partPath).Length;
                }

                using var request = CreateDownloadRequest(uri);
                if (existingPartBytes > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(existingPartBytes, null);
                }

                using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (DownloadStallTimeout > TimeSpan.Zero && DownloadStallTimeout != Timeout.InfiniteTimeSpan)
                {
                    headerCts.CancelAfter(DownloadStallTimeout);
                }

                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);

                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existingPartBytes > 0)
                {
                    TryDeleteFile(partPath);
                    existingPartBytes = 0;
                    throw new HttpRequestException(
                        $"Server returned HTTP 416 for resume offset on '{fileName}'; restarting cleanly.",
                        null,
                        response.StatusCode);
                }

                if (IsTransientStatus(response.StatusCode))
                {
                    throw new HttpRequestException(
                        $"Transient HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) downloading '{fileName}'.",
                        null,
                        response.StatusCode);
                }

                response.EnsureSuccessStatusCode();

                var canAppend = response.StatusCode == HttpStatusCode.PartialContent
                    && existingPartBytes > 0
                    && IsMatchingContentRangeStart(response.Content.Headers.ContentRange, existingPartBytes);

                long totalBytes;
                long received;
                FileMode fileMode;

                if (canAppend)
                {
                    resumedAnyAttempt = true;
                    fileMode = FileMode.Append;
                    received = existingPartBytes;
                    totalBytes = response.Content.Headers.ContentRange?.Length
                        ?? (response.Content.Headers.ContentLength.HasValue
                            ? existingPartBytes + response.Content.Headers.ContentLength.Value
                            : -1L);
                }
                else
                {
                    fileMode = FileMode.Create;
                    received = 0;
                    totalBytes = response.Content.Headers.ContentLength ?? -1L;
                }

                await using var networkStream = await response.Content.ReadAsStreamAsync(headerCts.Token);
                await using (var fileStream = new FileStream(
                    partPath,
                    fileMode,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 64 * 1024,
                    useAsync: true))
                {
                    var buffer = new byte[64 * 1024];
                    int read;

                    while (true)
                    {
                        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        if (DownloadStallTimeout > TimeSpan.Zero && DownloadStallTimeout != Timeout.InfiniteTimeSpan)
                        {
                            readCts.CancelAfter(DownloadStallTimeout);
                        }

                        read = await networkStream.ReadAsync(buffer.AsMemory(0, buffer.Length), readCts.Token);
                        if (read <= 0)
                        {
                            break;
                        }

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                        received += read;
                        cumulativeNetworkBytes += read;

                        var elapsedSec = Math.Max(0.001, transferClock.Elapsed.TotalSeconds);
                        var bytesPerSec = cumulativeNetworkBytes / elapsedSec;
                        double? etaSeconds = totalBytes > 0 && bytesPerSec > 1.0 && totalBytes >= received
                            ? (totalBytes - received) / bytesPerSec
                            : null;

                        var pct = totalBytes > 0
                            ? Math.Clamp(received * 100.0 / totalBytes, 0, 100)
                            : 0;

                        progress?.Report(new UpdateProgress(
                            UpdateStage.Downloading,
                            fileName,
                            received,
                            Math.Max(totalBytes, received),
                            fileIndex,
                            Math.Max(1, totalFiles),
                            pct,
                            $"Downloading {fileName}...",
                            BytesPerSecond: bytesPerSec,
                            EstimatedRemainingSeconds: etaSeconds));
                    }

                    await fileStream.FlushAsync(ct);
                }

                if (totalBytes > 0 && received < totalBytes)
                {
                    throw new IOException(
                        $"Truncated download for '{fileName}': received {received} of {totalBytes} bytes.");
                }

                File.Move(partPath, fullDest, overwrite: true);
                var finalSize = new FileInfo(fullDest).Length;
                return new DownloadTransferResult(cumulativeNetworkBytes, finalSize, resumedAnyAttempt);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDeleteFile(partPath);
                throw;
            }
            catch (Exception ex) when (attempt < maxRetries && IsRetryableException(ex, ct))
            {
                // Preserve partPath on retryable errors so the next attempt can resume via HTTP Range!
                lastException = ex;
                var delay = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * Math.Pow(2, attempt));
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct);
                }
            }
            catch (Exception ex)
            {
                TryDeleteFile(partPath);
                lastException = ex;
                break;
            }
        }

        TryDeleteFile(partPath);
        throw new IOException(
            $"Failed to download '{fileName}' after {maxRetries + 1} attempt(s): {lastException?.Message}",
            lastException);
    }

    /// <summary>
    /// Downloads text content (such as manifest JSON, .sha256, or .sig files) with retries.
    /// </summary>
    public async Task<string> DownloadStringAsync(
        string url,
        int maxRetries = 2,
        TimeSpan? initialBackoff = null,
        CancellationToken ct = default)
    {
        var bytes = await DownloadBytesAsync(url, maxRetries, initialBackoff, ct);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Downloads small binary metadata/signature payloads into memory with retries.
    /// </summary>
    public async Task<byte[]> DownloadBytesAsync(
        string url,
        int maxRetries = 2,
        TimeSpan? initialBackoff = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (!IsAllowedDownloadUri(url, out var uri))
        {
            throw new InvalidOperationException($"Blocked unsafe download URL '{url}'. Only HTTPS URLs are permitted.");
        }

        var baseDelay = initialBackoff ?? TimeSpan.FromMilliseconds(300);
        Exception? lastException = null;

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(_apiTimeout);
                using var request = CreateDownloadRequest(uri);
                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, reqCts.Token);

                if (IsTransientStatus(response.StatusCode))
                {
                    throw new HttpRequestException(
                        $"Transient HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).",
                        null,
                        response.StatusCode);
                }

                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync(reqCts.Token);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < maxRetries && IsRetryableException(ex, ct))
            {
                lastException = ex;
                var delay = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * Math.Pow(2, attempt));
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct);
                }
            }
            catch (Exception ex)
            {
                lastException = ex;
                break;
            }
        }

        throw new IOException(
            $"Failed to download '{url}' after {maxRetries + 1} attempt(s): {lastException?.Message}",
            lastException);
    }

    private static HttpRequestMessage CreateGitHubApiRequest(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.UserAgent.ParseAdd(DefaultUserAgent);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(GitHubAcceptHeader));
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        return req;
    }

    private static HttpRequestMessage CreateDownloadRequest(Uri uri)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.UserAgent.ParseAdd(DefaultUserAgent);
        return req;
    }

    private static bool IsAllowedDownloadUri(string url, out Uri uri)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri!))
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback)
        {
            return true;
        }

        return false;
    }

    private static bool IsRateLimitedResponse(HttpResponseMessage response, int? rateRemaining)
    {
        if (response.StatusCode == (HttpStatusCode)429)
        {
            return true;
        }

        if (response.StatusCode == HttpStatusCode.Forbidden &&
            (rateRemaining == 0 || rateRemaining is null || response.Headers.RetryAfter is not null))
        {
            return true;
        }

        return false;
    }

    private static bool IsMatchingContentRangeStart(ContentRangeHeaderValue? contentRange, long expectedStart)
    {
        if (contentRange is null || !contentRange.HasRange || !contentRange.From.HasValue)
        {
            return false;
        }

        return contentRange.From.Value == expectedStart;
    }

    private static bool IsTransientStatus(HttpStatusCode code) =>
        code == HttpStatusCode.RequestTimeout
        || code == (HttpStatusCode)429
        || (int)code >= 500;

    private static bool IsRetryableException(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException
        || ex is IOException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    private static int? TryParseIntHeader(HttpResponseHeaders headers, string name)
    {
        if (headers.TryGetValues(name, out var values))
        {
            var first = values.FirstOrDefault();
            if (int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static DateTimeOffset? TryParseUnixTimestampHeader(HttpResponseHeaders headers, string name)
    {
        if (headers.TryGetValues(name, out var values))
        {
            var first = values.FirstOrDefault();
            if (long.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epochSeconds) && epochSeconds > 0)
            {
                return DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
            }
        }

        return null;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private static GitHubReleaseInfo CreateDefaultDryRunRelease(string owner, string repo)
    {
        var isModRepo = repo.Contains("mod", StringComparison.OrdinalIgnoreCase)
            || repo.Contains("pack", StringComparison.OrdinalIgnoreCase);

        if (isModRepo)
        {
            return new GitHubReleaseInfo(
                TagName: "v3.1.0",
                Version: "3.1.0",
                Name: "Dry-Run Mod Delta Package v3.1.0",
                Body: "[Dry-Run] Simulated mod delta release with updated track/car assets.",
                HtmlUrl: $"https://github.com/{owner}/{repo}/releases/tag/v3.1.0",
                PublishedAt: DateTimeOffset.UtcNow,
                Assets:
                [
                    new GitHubReleaseAsset(
                        "mod-update-manifest.json",
                        1024,
                        $"https://github.com/{owner}/{repo}/releases/download/v3.1.0/mod-update-manifest.json")
                ],
                RateLimitRemaining: 59);
        }

        return new GitHubReleaseInfo(
            TagName: "v3.1.0",
            Version: "3.1.0",
            Name: "Dry-Run Launcher Release v3.1.0",
            Body: "[Dry-Run] Simulated launcher release for safe offline testing.",
            HtmlUrl: $"https://github.com/{owner}/{repo}/releases/tag/v3.1.0",
            PublishedAt: DateTimeOffset.UtcNow,
            Assets:
            [
                new GitHubReleaseAsset(
                    "Rf1Launcher-win-x64.zip",
                    1024 * 1024,
                    $"https://github.com/{owner}/{repo}/releases/download/v3.1.0/Rf1Launcher-win-x64.zip")
            ],
            RateLimitRemaining: 59);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }

        [JsonPropertyName("digest")]
        public string? Digest { get; set; }
    }
}
