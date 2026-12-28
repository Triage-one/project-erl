using System.Globalization;

namespace Rf1Launcher.Core.Results;

/// <summary>
/// Native C# analytical engine replicating core SimResults.net calculations:
/// theoretical best laps, personal/overall best highlighting, consistency with 21s outlier filter,
/// corrupted position/lap repair, fuel/pit analytics, vehicle class splitting, and chart series.
/// </summary>
public static class SimResultsAnalyzer
{
    public const double ConsistencyOutlierThresholdSeconds = 21.0;

    /// <summary>
    /// Returns the best valid lap record, preferring non-pit laps when any exist.
    /// </summary>
    public static RaceLapRecord? GetBestLap(IEnumerable<RaceLapRecord>? laps)
    {
        if (laps is null)
        {
            return null;
        }

        RaceLapRecord? bestNonPit = null;
        RaceLapRecord? bestAny = null;

        foreach (var lap in laps)
        {
            if (lap.LapTimeSeconds is not > 0.1)
            {
                continue;
            }

            if (bestAny is null || lap.LapTimeSeconds < bestAny.LapTimeSeconds)
            {
                bestAny = lap;
            }

            if (!lap.IsPitLap && (bestNonPit is null || lap.LapTimeSeconds < bestNonPit.LapTimeSeconds))
            {
                bestNonPit = lap;
            }
        }

        return bestNonPit ?? bestAny;
    }

    /// <summary>
    /// Returns the theoretical best lap time (sum of best S1 + S2 + S3 across valid sectors).
    /// </summary>
    public static double? GetBestLapBySector(IEnumerable<RaceLapRecord>? laps)
    {
        if (laps is null)
        {
            return null;
        }

        double? s1 = null;
        double? s2 = null;
        double? s3 = null;

        foreach (var lap in laps)
        {
            if (lap.Sector1Seconds is > 0.05 && (!s1.HasValue || lap.Sector1Seconds < s1.Value))
            {
                s1 = lap.Sector1Seconds;
            }

            if (lap.Sector2Seconds is > 0.05 && (!s2.HasValue || lap.Sector2Seconds < s2.Value))
            {
                s2 = lap.Sector2Seconds;
            }

            if (lap.Sector3Seconds is > 0.05 && (!s3.HasValue || lap.Sector3Seconds < s3.Value))
            {
                s3 = lap.Sector3Seconds;
            }
        }

        if (s1.HasValue && s2.HasValue && s3.HasValue)
        {
            return s1.Value + s2.Value + s3.Value;
        }

        return null;
    }

    /// <summary>
    /// Computes driver consistency as the average of non-PB valid laps minus PB,
    /// ignoring pit laps and outliers more than 21.0 seconds slower than PB.
    /// </summary>
    public static double? ComputeConsistencySeconds(IReadOnlyList<RaceLapRecord>? laps)
    {
        if (laps is null || laps.Count < 2)
        {
            return null;
        }

        var validNonPit = laps
            .Where(l => !l.IsPitLap && l.LapTimeSeconds is > 0.1)
            .ToList();

        if (validNonPit.Count < 2)
        {
            return null;
        }

        var pbLap = validNonPit.OrderBy(l => l.LapTimeSeconds!.Value).First();
        var pb = pbLap.LapTimeSeconds!.Value;

        var nonPbValid = validNonPit
            .Where(l => !ReferenceEquals(l, pbLap))
            .Select(l => l.LapTimeSeconds!.Value)
            .Where(t => (t - pb) <= ConsistencyOutlierThresholdSeconds)
            .ToList();

        if (nonPbValid.Count == 0)
        {
            return null;
        }

        var diff = nonPbValid.Average() - pb;
        return diff < 0 ? 0 : diff;
    }

    /// <summary>
    /// Computes start fuel, end fuel, total fuel consumed (accounting for refuels), and average per lap.
    /// </summary>
    public static DriverFuelStats? ComputeFuelStats(IReadOnlyList<RaceLapRecord>? laps)
    {
        if (laps is null || laps.Count == 0)
        {
            return null;
        }

        var fuelLaps = laps.Where(l => l.FuelLevel.HasValue).ToList();
        if (fuelLaps.Count == 0)
        {
            return null;
        }

        var startFuel = fuelLaps[0].FuelLevel!.Value;
        var endFuel = fuelLaps[^1].FuelLevel!.Value;

        double totalUsed = 0;
        var intervals = 0;

        for (var i = 1; i < fuelLaps.Count; i++)
        {
            var prev = fuelLaps[i - 1].FuelLevel!.Value;
            var curr = fuelLaps[i].FuelLevel!.Value;
            if (prev >= curr)
            {
                totalUsed += (prev - curr);
                intervals++;
            }
        }

        double? avgPerLap = intervals > 0 ? totalUsed / intervals : null;

        return new DriverFuelStats(
            StartFuel: startFuel,
            EndFuel: endFuel,
            TotalFuelUsed: intervals > 0 ? totalUsed : null,
            AverageFuelPerLap: avgPerLap);
    }

    /// <summary>
    /// Extracts pit stop events from lap records flagged with <c>pit="1"</c>.
    /// </summary>
    public static IReadOnlyList<PitStopRecord> ComputePitStops(IReadOnlyList<RaceLapRecord>? laps)
    {
        if (laps is null || laps.Count == 0)
        {
            return Array.Empty<PitStopRecord>();
        }

        var stops = new List<PitStopRecord>();
        for (var i = 0; i < laps.Count; i++)
        {
            var lap = laps[i];
            if (!lap.IsPitLap)
            {
                continue;
            }

            var nextFuel = (i + 1 < laps.Count) ? laps[i + 1].FuelLevel : null;
            stops.Add(new PitStopRecord(
                LapNumber: lap.LapNumber,
                ElapsedTimeSeconds: lap.ElapsedTimeSeconds,
                TimeFormatted: lap.ElapsedTimeSeconds.HasValue
                    ? RaceLogParser.FormatSecondsValue(lap.ElapsedTimeSeconds.Value)
                    : "-",
                FuelBefore: lap.FuelLevel,
                FuelAfter: nextFuel,
                FrontCompound: lap.FrontCompound,
                RearCompound: lap.RearCompound));
        }

        return stops;
    }

    /// <summary>
    /// Flags personal-best and overall-best laps and sectors across all drivers.
    /// </summary>
    public static (IReadOnlyList<RaceDriverResult> Drivers, double? OverallBestLap, string OverallBestDriver, double? OverallTheoreticalBest)
        ApplyLapAndSectorHighlights(IReadOnlyList<RaceDriverResult> drivers)
    {
        if (drivers.Count == 0)
        {
            return (drivers, null, string.Empty, null);
        }

        double? overallBestLap = null;
        var overallBestDriver = string.Empty;
        double? overallS1 = null;
        double? overallS2 = null;
        double? overallS3 = null;

        foreach (var d in drivers)
        {
            var bestLap = GetBestLap(d.LapRecords);
            if (bestLap?.LapTimeSeconds is > 0.1 &&
                (!overallBestLap.HasValue || bestLap.LapTimeSeconds < overallBestLap.Value))
            {
                overallBestLap = bestLap.LapTimeSeconds;
                overallBestDriver = d.DriverName;
            }

            if (d.LapRecords is null)
            {
                continue;
            }

            foreach (var lap in d.LapRecords)
            {
                if (lap.Sector1Seconds is > 0.05 && (!overallS1.HasValue || lap.Sector1Seconds < overallS1.Value))
                {
                    overallS1 = lap.Sector1Seconds;
                }

                if (lap.Sector2Seconds is > 0.05 && (!overallS2.HasValue || lap.Sector2Seconds < overallS2.Value))
                {
                    overallS2 = lap.Sector2Seconds;
                }

                if (lap.Sector3Seconds is > 0.05 && (!overallS3.HasValue || lap.Sector3Seconds < overallS3.Value))
                {
                    overallS3 = lap.Sector3Seconds;
                }
            }
        }

        double? overallTheoretical = (overallS1.HasValue && overallS2.HasValue && overallS3.HasValue)
            ? overallS1.Value + overallS2.Value + overallS3.Value
            : null;

        var updatedDrivers = new List<RaceDriverResult>(drivers.Count);
        foreach (var d in drivers)
        {
            if (d.LapRecords is null || d.LapRecords.Count == 0)
            {
                updatedDrivers.Add(d);
                continue;
            }

            var pbLap = GetBestLap(d.LapRecords)?.LapTimeSeconds;
            var pbS1 = d.LapRecords.Where(l => l.Sector1Seconds is > 0.05).Select(l => l.Sector1Seconds).Min();
            var pbS2 = d.LapRecords.Where(l => l.Sector2Seconds is > 0.05).Select(l => l.Sector2Seconds).Min();
            var pbS3 = d.LapRecords.Where(l => l.Sector3Seconds is > 0.05).Select(l => l.Sector3Seconds).Min();

            var highlightedLaps = new List<RaceLapRecord>(d.LapRecords.Count);
            foreach (var lap in d.LapRecords)
            {
                var isPbLap = pbLap.HasValue && lap.LapTimeSeconds.HasValue &&
                              Math.Abs(lap.LapTimeSeconds.Value - pbLap.Value) < 0.0005;
                var isObLap = overallBestLap.HasValue && lap.LapTimeSeconds.HasValue &&
                              Math.Abs(lap.LapTimeSeconds.Value - overallBestLap.Value) < 0.0005;

                var isPbS1 = pbS1.HasValue && lap.Sector1Seconds.HasValue &&
                             Math.Abs(lap.Sector1Seconds.Value - pbS1.Value) < 0.0005;
                var isObS1 = overallS1.HasValue && lap.Sector1Seconds.HasValue &&
                             Math.Abs(lap.Sector1Seconds.Value - overallS1.Value) < 0.0005;

                var isPbS2 = pbS2.HasValue && lap.Sector2Seconds.HasValue &&
                             Math.Abs(lap.Sector2Seconds.Value - pbS2.Value) < 0.0005;
                var isObS2 = overallS2.HasValue && lap.Sector2Seconds.HasValue &&
                             Math.Abs(lap.Sector2Seconds.Value - overallS2.Value) < 0.0005;

                var isPbS3 = pbS3.HasValue && lap.Sector3Seconds.HasValue &&
                             Math.Abs(lap.Sector3Seconds.Value - pbS3.Value) < 0.0005;
                var isObS3 = overallS3.HasValue && lap.Sector3Seconds.HasValue &&
                             Math.Abs(lap.Sector3Seconds.Value - overallS3.Value) < 0.0005;

                highlightedLaps.Add(lap with
                {
                    IsPersonalBestLap = isPbLap,
                    IsOverallBestLap = isObLap,
                    IsPersonalBestS1 = isPbS1,
                    IsOverallBestS1 = isObS1,
                    IsPersonalBestS2 = isPbS2,
                    IsOverallBestS2 = isObS2,
                    IsPersonalBestS3 = isPbS3,
                    IsOverallBestS3 = isObS3
                });
            }

            updatedDrivers.Add(d with { LapRecords = highlightedLaps });
        }

        return (updatedDrivers, overallBestLap, overallBestDriver, overallTheoretical);
    }

    /// <summary>
    /// Detects and repairs corrupted rFactor 1 standings (missing/zero/duplicate Position,
    /// inverted lap ordering in races, or missing FinishStatus).
    /// </summary>
    public static (IReadOnlyList<RaceDriverResult> Drivers, bool Repaired) RepairCorruptedStandingsIfNeeded(
        IReadOnlyList<RaceDriverResult> drivers,
        string sessionType)
    {
        if (drivers.Count == 0)
        {
            return (drivers, false);
        }

        var isRace = string.Equals(sessionType, "Race", StringComparison.OrdinalIgnoreCase);

        var hasInvalidPos = drivers.Any(d => !d.Position.HasValue || d.Position.Value <= 0);
        var seenPositions = new HashSet<int>();
        var hasDuplicatePos = false;
        foreach (var d in drivers)
        {
            if (d.Position is > 0 && !seenPositions.Add(d.Position.Value))
            {
                hasDuplicatePos = true;
                break;
            }
        }

        var hasInvertedRaceLaps = false;
        if (isRace && !hasInvalidPos && !hasDuplicatePos)
        {
            var orderedByPos = drivers.OrderBy(d => d.Position!.Value).ToList();
            for (var i = 1; i < orderedByPos.Count; i++)
            {
                if (orderedByPos[i].Laps > orderedByPos[i - 1].Laps)
                {
                    hasInvertedRaceLaps = true;
                    break;
                }
            }
        }

        if (!hasInvalidPos && !hasDuplicatePos && !hasInvertedRaceLaps)
        {
            var cleanSorted = drivers
                .OrderBy(d => d.Position ?? int.MaxValue)
                .ThenByDescending(d => d.Laps)
                .ToList();
            return (cleanSorted, false);
        }

        List<RaceDriverResult> repaired;
        if (isRace)
        {
            repaired = drivers
                .OrderByDescending(d => d.Laps)
                .ThenBy(d => d.FinishTimeSeconds is > 0 ? 0 : 1)
                .ThenBy(d => d.FinishTimeSeconds ?? double.MaxValue)
                .ThenBy(d => d.BestLapSeconds is > 0 ? 0 : 1)
                .ThenBy(d => d.BestLapSeconds ?? double.MaxValue)
                .ToList();
        }
        else
        {
            repaired = drivers
                .OrderBy(d => d.BestLapSeconds is > 0 ? 0 : 1)
                .ThenBy(d => d.BestLapSeconds ?? double.MaxValue)
                .ThenByDescending(d => d.Laps)
                .ToList();
        }

        var result = new List<RaceDriverResult>(repaired.Count);
        for (var i = 0; i < repaired.Count; i++)
        {
            var d = repaired[i];
            var status = d.Status;
            if (string.IsNullOrWhiteSpace(d.FinishStatus))
            {
                status = d.FinishTimeSeconds is > 0
                    ? "Finished Normally"
                    : (d.Laps > 0 ? "Classified" : "DNF");
            }

            result.Add(d with
            {
                Position = i + 1,
                Status = status
            });
        }

        return (result, true);
    }

    /// <summary>
    /// Computes Gap-to-Leader strings for all drivers in a sorted standings list.
    /// </summary>
    public static IReadOnlyList<RaceDriverResult> ComputeGapsToLeader(
        IReadOnlyList<RaceDriverResult> drivers,
        string sessionType)
    {
        if (drivers.Count == 0)
        {
            return drivers;
        }

        var isRace = string.Equals(sessionType, "Race", StringComparison.OrdinalIgnoreCase);
        var leader = drivers[0];
        var result = new List<RaceDriverResult>(drivers.Count);

        for (var i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            string gap;
            if (i == 0)
            {
                gap = "-";
            }
            else if (isRace)
            {
                var lapDiff = leader.Laps - d.Laps;
                if (lapDiff > 0)
                {
                    gap = lapDiff == 1 ? "+1 Lap" : $"+{lapDiff} Laps";
                }
                else if (leader.FinishTimeSeconds is > 0 && d.FinishTimeSeconds is > 0)
                {
                    var diff = d.FinishTimeSeconds.Value - leader.FinishTimeSeconds.Value;
                    gap = diff >= 0 ? $"+{diff.ToString("0.000", CultureInfo.InvariantCulture)}s" : "-";
                }
                else
                {
                    gap = string.IsNullOrWhiteSpace(d.Status) ? "-" : d.Status;
                }
            }
            else
            {
                if (leader.BestLapSeconds is > 0 && d.BestLapSeconds is > 0)
                {
                    var diff = d.BestLapSeconds.Value - leader.BestLapSeconds.Value;
                    gap = diff >= 0 ? $"+{diff.ToString("0.000", CultureInfo.InvariantCulture)}s" : "-";
                }
                else
                {
                    gap = "-";
                }
            }

            result.Add(d with { GapToLeaderFormatted = gap });
        }

        return result;
    }

    /// <summary>
    /// Filters drivers by vehicle class and recalculates class positions and gaps.
    /// </summary>
    public static IReadOnlyList<RaceDriverResult> FilterAndRankByClass(
        RaceLogMetadata metadata,
        string? carClassFilter)
    {
        if (string.IsNullOrWhiteSpace(carClassFilter) ||
            string.Equals(carClassFilter, "All", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(carClassFilter, "All Classes", StringComparison.OrdinalIgnoreCase))
        {
            return metadata.Drivers;
        }

        var filtered = metadata.Drivers
            .Where(d => string.Equals(d.CarClass, carClassFilter, StringComparison.OrdinalIgnoreCase))
            .Select((d, idx) => d with { Position = idx + 1 })
            .ToList();

        return ComputeGapsToLeader(filtered, metadata.SessionType);
    }

    /// <summary>
    /// Builds lightweight lap-by-lap position and gap-to-leader series for WPF Canvas charting.
    /// </summary>
    public static RaceChartDataset BuildChartData(IReadOnlyList<RaceDriverResult> drivers)
    {
        if (drivers.Count == 0)
        {
            return new RaceChartDataset(0, 0, 0, Array.Empty<DriverChartSeries>());
        }

        var maxLap = drivers
            .SelectMany(d => d.LapRecords ?? Array.Empty<RaceLapRecord>())
            .Select(l => l.LapNumber)
            .DefaultIfEmpty(0)
            .Max();

        if (maxLap <= 0)
        {
            return new RaceChartDataset(0, drivers.Count, 0, Array.Empty<DriverChartSeries>());
        }

        // Compute leader elapsed time per lap (minimum positive et at that lap)
        var leaderEtByLap = new Dictionary<int, double>();
        for (var lapNum = 1; lapNum <= maxLap; lapNum++)
        {
            double? minEt = null;
            foreach (var d in drivers)
            {
                var lap = d.LapRecords?.FirstOrDefault(l => l.LapNumber == lapNum);
                if (lap?.ElapsedTimeSeconds is > 0 && (!minEt.HasValue || lap.ElapsedTimeSeconds < minEt.Value))
                {
                    minEt = lap.ElapsedTimeSeconds;
                }
            }

            if (minEt.HasValue)
            {
                leaderEtByLap[lapNum] = minEt.Value;
            }
        }

        double maxGapSeconds = 0;
        var seriesList = new List<DriverChartSeries>(drivers.Count);

        foreach (var d in drivers)
        {
            var laps = d.LapRecords;
            if (laps is null || laps.Count == 0)
            {
                continue;
            }

            var posPoints = new List<ChartDataPoint>();
            var gapPoints = new List<ChartDataPoint>();

            foreach (var lap in laps.OrderBy(l => l.LapNumber))
            {
                if (lap.Position is > 0)
                {
                    posPoints.Add(new ChartDataPoint(lap.LapNumber, lap.Position.Value));
                }

                if (lap.ElapsedTimeSeconds is > 0 &&
                    leaderEtByLap.TryGetValue(lap.LapNumber, out var leaderEt))
                {
                    var gap = Math.Max(0, lap.ElapsedTimeSeconds.Value - leaderEt);
                    gapPoints.Add(new ChartDataPoint(lap.LapNumber, gap));
                    if (gap > maxGapSeconds)
                    {
                        maxGapSeconds = gap;
                    }
                }
            }

            if (posPoints.Count > 0 || gapPoints.Count > 0)
            {
                seriesList.Add(new DriverChartSeries(
                    DriverName: d.DriverName,
                    FinalPosition: d.Position ?? int.MaxValue,
                    PositionPoints: posPoints,
                    GapPoints: gapPoints));
            }
        }

        return new RaceChartDataset(
            MaxLap: maxLap,
            MaxPosition: Math.Max(1, drivers.Count),
            MaxGapSeconds: Math.Max(1.0, maxGapSeconds),
            Series: seriesList);
    }
}

public sealed record ChartDataPoint(int LapNumber, double Value);

public sealed record DriverChartSeries(
    string DriverName,
    int FinalPosition,
    IReadOnlyList<ChartDataPoint> PositionPoints,
    IReadOnlyList<ChartDataPoint> GapPoints);

public sealed record RaceChartDataset(
    int MaxLap,
    int MaxPosition,
    double MaxGapSeconds,
    IReadOnlyList<DriverChartSeries> Series);
