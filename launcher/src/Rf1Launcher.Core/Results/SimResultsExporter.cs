using System.Net;
using System.Text;

namespace Rf1Launcher.Core.Results;

/// <summary>
/// Helpers for integrating archived rFactor 1 XML logs with <c>mauserrifle/simresults</c>
/// (web viewer URLs, PHP <c>Simresults\Data_Reader</c> snippet generation, and offline static HTML reports).
/// </summary>
public static class SimResultsExporter
{
    public const string DefaultPublicViewerUrl = "https://simresults.net/";

    public static (bool IsValid, string ResolvedUrl, string? Warning) BuildViewerUrl(string? configuredUrl)
    {
        if (string.IsNullOrWhiteSpace(configuredUrl))
        {
            return (true, DefaultPublicViewerUrl, null);
        }

        var trimmed = configuredUrl.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return (true, uri.AbsoluteUri, null);
        }

        return (false, DefaultPublicViewerUrl,
            $"Invalid SimResults URL '{trimmed}'. Falling back to {DefaultPublicViewerUrl}.");
    }

    public static string GeneratePhpImportSnippet(string xmlFilePath, string? autoloadPath = null)
    {
        var safeXmlPath = EscapePhpSingleQuotedString(xmlFilePath ?? string.Empty);
        var safeAutoload = string.IsNullOrWhiteSpace(autoloadPath)
            ? "__DIR__ . '/vendor/autoload.php'"
            : $"'{EscapePhpSingleQuotedString(autoloadPath)}'";

        return string.Join(Environment.NewLine,
        [
            "<?php",
            "// Requires mauserrifle/simresults (https://github.com/mauserrifle/simresults)",
            $"require {safeAutoload};",
            "",
            $"$xmlPath = '{safeXmlPath}';",
            "$reader = \\Simresults\\Data_Reader::factory($xmlPath);",
            "$sessions = $reader->getSessions();",
            "",
            "foreach ($sessions as $session) {",
            "    echo $session->getName() . \" - \" . $session->getTrack()->getVenue() . PHP_EOL;",
            "    foreach ($session->getParticipants() as $participant) {",
            "        echo sprintf('#%d %s (%d laps)%s',",
            "            $participant->getPosition(),",
            "            $participant->getDriver()->getName(),",
            "            $participant->getNumberOfLaps(),",
            "            PHP_EOL",
            "        );",
            "    }",
            "}"
        ]);
    }

    public static string GenerateStaticHtmlReport(RaceLogMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var title = string.IsNullOrWhiteSpace(metadata.TrackVenue)
            ? metadata.FileName
            : $"{metadata.TrackVenue} — {metadata.SessionType}";

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"utf-8\" />");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\" />");
        sb.AppendLine($"  <title>{E(title)} | rFChallenge99-02 Results</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine("    body { font-family: 'Segoe UI', Arial, sans-serif; background: #181a1d; color: #e8eaed; margin: 0; padding: 24px; }");
        sb.AppendLine("    .card { background: #26292e; border: 1px solid #363a42; padding: 18px; margin-bottom: 18px; }");
        sb.AppendLine("    h1 { margin: 0 0 8px 0; font-size: 20px; color: #f26522; }");
        sb.AppendLine("    .meta { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 10px; font-size: 13px; color: #9aa0a6; }");
        sb.AppendLine("    .meta strong { color: #e8eaed; display: block; font-size: 14px; }");
        sb.AppendLine("    table { width: 100%; border-collapse: collapse; font-size: 13px; }");
        sb.AppendLine("    th { text-align: left; background: #2e3238; color: #e8eaed; padding: 9px 10px; border-bottom: 2px solid #f26522; }");
        sb.AppendLine("    td { padding: 8px 10px; border-bottom: 1px solid #363a42; }");
        sb.AppendLine("    tr:nth-child(even) { background: #202328; }");
        sb.AppendLine("    .mono { font-family: Consolas, monospace; }");
        sb.AppendLine("    .warn { background: #3a2a14; border: 1px solid #d99b26; color: #ffd580; padding: 10px 12px; margin-bottom: 16px; }");
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("  <div class=\"card\">");
        sb.AppendLine($"    <h1>{E(title)}</h1>");

        if (!string.IsNullOrWhiteSpace(metadata.ParseWarning))
        {
            sb.AppendLine($"    <div class=\"warn\">Warning: {E(metadata.ParseWarning)}</div>");
        }

        var dateText = metadata.SessionDate?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "Unknown";
        sb.AppendLine("    <div class=\"meta\">");
        sb.AppendLine($"      <div>Session<span><strong>{E(metadata.SessionType)}</strong></span></div>");
        sb.AppendLine($"      <div>Date<span><strong>{E(dateText)}</strong></span></div>");
        sb.AppendLine($"      <div>Track Venue<span><strong>{E(Fallback(metadata.TrackVenue))}</strong></span></div>");
        sb.AppendLine($"      <div>Course / Event<span><strong>{E(Fallback(metadata.TrackCourse))}</strong></span></div>");
        sb.AppendLine($"      <div>Server<span><strong>{E(Fallback(metadata.ServerName))}</strong></span></div>");
        sb.AppendLine($"      <div>Drivers<span><strong>{metadata.DriverCount}</strong></span></div>");
        sb.AppendLine("    </div>");
        sb.AppendLine("  </div>");

        sb.AppendLine("  <div class=\"card\">");
        sb.AppendLine("    <table>");
        sb.AppendLine("      <thead>");
        sb.AppendLine("        <tr><th>Pos</th><th>Driver</th><th>Car</th><th>Team</th><th>Laps</th><th>Grid</th><th>Pits</th><th>Best Lap</th><th>Finish / Time</th><th>Status</th></tr>");
        sb.AppendLine("      </thead>");
        sb.AppendLine("      <tbody>");

        foreach (var d in metadata.Drivers)
        {
            var pos = d.Position?.ToString() ?? "-";
            var grid = d.GridPos?.ToString() ?? "-";
            sb.AppendLine(
                $"        <tr>" +
                $"<td class=\"mono\">{E(pos)}</td>" +
                $"<td>{E(d.DriverName)}</td>" +
                $"<td>{E(Fallback(d.CarType))}</td>" +
                $"<td>{E(Fallback(d.TeamName))}</td>" +
                $"<td class=\"mono\">{d.Laps}</td>" +
                $"<td class=\"mono\">{E(grid)}</td>" +
                $"<td class=\"mono\">{d.PitStops}</td>" +
                $"<td class=\"mono\">{E(Fallback(d.BestLapTime))}</td>" +
                $"<td class=\"mono\">{E(Fallback(d.FinishTime))}</td>" +
                $"<td>{E(Fallback(d.Status))}</td>" +
                $"</tr>");
        }

        sb.AppendLine("      </tbody>");
        sb.AppendLine("    </table>");
        sb.AppendLine("  </div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    public static async Task ExportHtmlReportAsync(
        RaceLogMetadata metadata,
        string outputHtmlPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(outputHtmlPath))
        {
            throw new ArgumentException("Output HTML path cannot be empty.", nameof(outputHtmlPath));
        }

        var dir = Path.GetDirectoryName(outputHtmlPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var html = GenerateStaticHtmlReport(metadata);
        await File.WriteAllTextAsync(outputHtmlPath, html, new UTF8Encoding(false), ct);
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);

    private static string Fallback(string value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string EscapePhpSingleQuotedString(string input) =>
        input.Replace("\\", "\\\\").Replace("'", "\\'");
}
