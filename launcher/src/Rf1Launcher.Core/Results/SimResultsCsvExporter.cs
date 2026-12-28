using System.Globalization;
using System.Text;

namespace Rf1Launcher.Core.Results;

/// <summary>
/// Exports parsed rFactor 1 race standings and lap-by-lap telemetry to RFC 4180 CSV files.
/// </summary>
public static class SimResultsCsvExporter
{
    public static string GenerateStandingsCsv(RaceLogMetadata metadata, string? carClassFilter = null)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var drivers = SimResultsAnalyzer.FilterAndRankByClass(metadata, carClassFilter);
        var sb = new StringBuilder();
        sb.AppendLine("Pos,Driver,Control,Car,Class,Team,Laps,Grid,Pits,BestLap,TheoreticalBest,Consistency,FinishTime,Gap,Status,FrontCompound,RearCompound,FuelStart,FuelEnd,FuelAvg");

        foreach (var d in drivers)
        {
            var row = new[]
            {
                d.Position?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                d.DriverName,
                d.ControlType,
                d.CarType,
                d.CarClass,
                d.TeamName,
                d.Laps.ToString(CultureInfo.InvariantCulture),
                d.GridPos?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                d.PitStops.ToString(CultureInfo.InvariantCulture),
                d.BestLapTime,
                d.TheoreticalBestFormatted,
                d.ConsistencyFormatted,
                d.FinishTime,
                d.GapToLeaderFormatted,
                d.Status,
                d.FrontCompound,
                d.RearCompound,
                d.FuelStats?.StartFuel?.ToString("0.0", CultureInfo.InvariantCulture) ?? string.Empty,
                d.FuelStats?.EndFuel?.ToString("0.0", CultureInfo.InvariantCulture) ?? string.Empty,
                d.FuelStats?.AverageFuelPerLap?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty
            };

            sb.AppendLine(string.Join(",", row.Select(EscapeCsv)));
        }

        return sb.ToString();
    }

    public static string GenerateLapsCsv(RaceLogMetadata metadata, string? carClassFilter = null)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var drivers = SimResultsAnalyzer.FilterAndRankByClass(metadata, carClassFilter);
        var sb = new StringBuilder();
        sb.AppendLine("Driver,CarClass,Lap,Position,LapTime,S1,S2,S3,ET,Fuel,TireFL,TireFR,TireRL,TireRR,FrontCompound,RearCompound,Pit,PersonalBest,OverallBest");

        foreach (var d in drivers)
        {
            if (d.LapRecords is null)
            {
                continue;
            }

            foreach (var l in d.LapRecords)
            {
                var row = new[]
                {
                    d.DriverName,
                    d.CarClass,
                    l.LapNumber.ToString(CultureInfo.InvariantCulture),
                    l.Position?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    l.LapTimeFormatted,
                    l.Sector1Formatted,
                    l.Sector2Formatted,
                    l.Sector3Formatted,
                    l.ElapsedTimeSeconds?.ToString("0.000", CultureInfo.InvariantCulture) ?? string.Empty,
                    l.FuelLevel?.ToString("0.0", CultureInfo.InvariantCulture) ?? string.Empty,
                    l.TireWearFL?.ToString("0.000", CultureInfo.InvariantCulture) ?? string.Empty,
                    l.TireWearFR?.ToString("0.000", CultureInfo.InvariantCulture) ?? string.Empty,
                    l.TireWearRL?.ToString("0.000", CultureInfo.InvariantCulture) ?? string.Empty,
                    l.TireWearRR?.ToString("0.000", CultureInfo.InvariantCulture) ?? string.Empty,
                    l.FrontCompound,
                    l.RearCompound,
                    l.IsPitLap ? "1" : "0",
                    l.IsPersonalBestLap ? "1" : "0",
                    l.IsOverallBestLap ? "1" : "0"
                };

                sb.AppendLine(string.Join(",", row.Select(EscapeCsv)));
            }
        }

        return sb.ToString();
    }

    public static async Task ExportStandingsCsvAsync(
        RaceLogMetadata metadata,
        string outputPath,
        string? carClassFilter = null,
        CancellationToken ct = default)
    {
        EnsureDirectory(outputPath);
        var csv = GenerateStandingsCsv(metadata, carClassFilter);
        await File.WriteAllTextAsync(outputPath, csv, new UTF8Encoding(false), ct);
    }

    public static async Task ExportLapsCsvAsync(
        RaceLogMetadata metadata,
        string outputPath,
        string? carClassFilter = null,
        CancellationToken ct = default)
    {
        EnsureDirectory(outputPath);
        var csv = GenerateLapsCsv(metadata, carClassFilter);
        await File.WriteAllTextAsync(outputPath, csv, new UTF8Encoding(false), ct);
    }

    private static void EnsureDirectory(string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Output CSV path cannot be empty.", nameof(outputPath));
        }

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }
}
