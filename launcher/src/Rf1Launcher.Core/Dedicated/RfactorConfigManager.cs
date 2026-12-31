using System.Runtime.InteropServices;
using System.Text;

namespace Rf1Launcher.Core.Dedicated;

/// <summary>
/// Discovers rFactor 1 profiles, .rfm mods, and .gdb tracks, and non-destructively updates
/// Config.ini, UserData/&lt;Profile&gt;/Multiplayer.ini, &lt;Profile&gt;.plr, and Dedicated&lt;Mod&gt;.ini
/// using legacy Windows ANSI codepage I/O matching rFactor 1.
/// </summary>
public sealed class RfactorConfigManager
{
    private const uint CpAcp = 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint dwFlags,
        byte[] lpMultiByteStr,
        int cbMultiByte,
        [Out] char[]? lpWideCharStr,
        int cchWideChar);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WideCharToMultiByte(
        uint codePage,
        uint dwFlags,
        char[] lpWideCharStr,
        int cchWideChar,
        [Out] byte[]? lpMultiByteStr,
        int cbMultiByte,
        IntPtr lpDefaultChar,
        IntPtr lpUsedDefaultChar);

    /// <summary>
    /// Discovers player profile names under UserData/ that contain a matching .plr file.
    /// </summary>
    public IReadOnlyList<string> DiscoverProfiles(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var userDataDir = Path.Combine(Path.GetFullPath(gameDir), "UserData");
        if (!Directory.Exists(userDataDir))
        {
            return Array.Empty<string>();
        }

        var profiles = new List<string>();
        foreach (var dir in Directory.EnumerateDirectories(userDataDir))
        {
            var name = Path.GetFileName(dir);
            if (File.Exists(Path.Combine(dir, $"{name}.plr")))
            {
                profiles.Add(name);
            }
        }

        profiles.Sort(StringComparer.OrdinalIgnoreCase);
        return profiles;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <c>UserData\&lt;profile&gt;\&lt;profile&gt;.plr</c> exists and looks
    /// like a real rFactor 1 driver profile rather than a missing file or a corrupt 2-line stub.
    /// </summary>
    public bool HasValidProfile(string gameDir, string profile)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || string.IsNullOrWhiteSpace(profile))
        {
            return false;
        }

        if (profile.Contains('/') || profile.Contains('\\') || profile.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var fullGameDir = Path.GetFullPath(gameDir);
        var plrPath = Path.Combine(fullGameDir, "UserData", profile, $"{profile}.plr");
        if (!File.Exists(plrPath))
        {
            return false;
        }

        try
        {
            var hasDriverSection = false;
            var hasSecondarySection = false;
            var nonEmptyLines = 0;

            foreach (var rawLine in ReadAllLinesLegacyAnsi(plrPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                nonEmptyLines++;
                if (trimmed.Equals("[ DRIVER ]", StringComparison.OrdinalIgnoreCase))
                {
                    hasDriverSection = true;
                }
                else if (trimmed.Equals("[ Graphic Options ]", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("[ Game Options ]", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("[ Race Conditions ]", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("[ Sound Options ]", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("[ Controls ]", StringComparison.OrdinalIgnoreCase))
                {
                    hasSecondarySection = true;
                }

                if (hasDriverSection && hasSecondarySection)
                {
                    return true;
                }
            }

            return hasDriverSection && nonEmptyLines >= 10;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Discovers .rfm mod names (without extension) under rFm/.
    /// </summary>
    public IReadOnlyList<string> DiscoverMods(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var rfmDir = Path.Combine(Path.GetFullPath(gameDir), "rFm");
        if (!Directory.Exists(rfmDir))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateFiles(rfmDir, "*.rfm", SearchOption.TopDirectoryOnly)
            .Select(f => Path.GetFileNameWithoutExtension(f)!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Discovers track names (.gdb filenames without extension) under GameData/Locations/.
    /// </summary>
    public IReadOnlyList<string> DiscoverTracks(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var locationsDir = Path.Combine(Path.GetFullPath(gameDir), "GameData", "Locations");
        if (!Directory.Exists(locationsDir))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateFiles(locationsDir, "*.gdb", SearchOption.AllDirectories)
            .Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Reads key=value pairs from an rFactor INI/PLR file (stripping surrounding quotes on values
    /// and ignoring // comments only outside double-quoted strings).
    /// </summary>
    public IReadOnlyDictionary<string, string> ReadIniValues(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in ReadAllLinesLegacyAnsi(filePath))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//") || trimmed.StartsWith(';') || IsSectionHeader(trimmed))
            {
                continue;
            }

            var eqIndex = trimmed.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = trimmed[..eqIndex].Trim();
            var valuePart = trimmed[(eqIndex + 1)..];
            var commentIdx = FindCommentOutsideQuotes(valuePart, 0);
            if (commentIdx >= 0)
            {
                valuePart = valuePart[..commentIdx];
            }

            var value = valuePart.Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            result[key] = value;
        }

        return result;
    }

    /// <summary>
    /// Non-destructively updates specified keys in an rFactor INI/PLR file, preserving comments,
    /// section boundaries (when <paramref name="targetSection"/> is specified), line ordering,
    /// and legacy Windows ANSI encoding.
    /// </summary>
    public void UpdateKeyValueLines(
        string filePath,
        IReadOnlyDictionary<string, string> updates,
        bool quoteValues = true,
        string? targetSection = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(updates);

        var lines = File.Exists(filePath)
            ? ReadAllLinesLegacyAnsi(filePath).ToList()
            : new List<string>();

        var remaining = new Dictionary<string, string>(updates, StringComparer.OrdinalIgnoreCase);
        if (remaining.Count == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(targetSection))
        {
            UpdateRange(lines, 0, lines.Count, remaining, quoteValues);
            foreach (var (key, value) in remaining)
            {
                lines.Add(FormatKeyValue(key, value, quoteValues));
            }
        }
        else
        {
            var normalizedTarget = NormalizeSectionName(targetSection);
            var (sectionStart, sectionEnd) = FindSectionBounds(lines, normalizedTarget);

            if (sectionStart >= 0)
            {
                UpdateRange(lines, sectionStart + 1, sectionEnd, remaining, quoteValues);
                if (remaining.Count > 0)
                {
                    var insertIndex = sectionEnd;
                    while (insertIndex > sectionStart + 1 && string.IsNullOrWhiteSpace(lines[insertIndex - 1]))
                    {
                        insertIndex--;
                    }

                    foreach (var (key, value) in remaining)
                    {
                        lines.Insert(insertIndex++, FormatKeyValue(key, value, quoteValues));
                    }
                }
            }
            else if (lines.Count > 0 && !HasAnySectionHeaders(lines))
            {
                // Headerless flat INI/PLR file (e.g., minimal test fixture): update existing keys in place
                // without creating duplicate entries under a newly appended section header.
                UpdateRange(lines, 0, lines.Count, remaining, quoteValues);
                foreach (var (key, value) in remaining)
                {
                    lines.Add(FormatKeyValue(key, value, quoteValues));
                }
            }
            else
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                {
                    lines.Add(string.Empty);
                }

                var headerText = targetSection.Trim();
                if (!headerText.StartsWith('[') || !headerText.EndsWith(']'))
                {
                    headerText = $"[{normalizedTarget}]";
                }

                lines.Add(headerText);
                foreach (var (key, value) in remaining)
                {
                    lines.Add(FormatKeyValue(key, value, quoteValues));
                }
            }
        }

        WriteAllLinesLegacyAnsi(filePath, lines);
    }

    /// <summary>
    /// Updates rFactor's root <c>Config.ini</c> under <c>[COMPONENTS]</c> using unquoted <c>Key=Value</c> syntax
    /// (for example <c>LanguagesFile=Turkish.dic</c> and <c>WindowedMode=1</c>).
    /// </summary>
    public void UpdateConfigIni(
        string gameDir,
        string? languagesFile = null,
        int? windowedMode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var path = Path.Combine(Path.GetFullPath(gameDir), "Config.ini");
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (languagesFile is not null)
        {
            ValidateSingleName(languagesFile, nameof(languagesFile));
            updates["LanguagesFile"] = languagesFile;
        }

        if (windowedMode.HasValue)
        {
            updates["WindowedMode"] = windowedMode.Value.ToString();
        }

        if (updates.Count > 0)
        {
            UpdateKeyValueLines(path, updates, quoteValues: false, targetSection: "[COMPONENTS]");
        }
    }

    /// <summary>
    /// Ensures <c>Plugins/RFE/Config/rfeweather.ini</c> exists with UDP broadcast enabled on port 1975
    /// and disables RFEWeather.dll's destructive automatic visual-settings disconnects
    /// (<c>RFEWeatherMinimumFXSettings = 0</c>, <c>RFEWeatherMinimumShadowSettings = 0</c>)
    /// so players are never randomly kicked for performance/graphics settings.
    /// </summary>
    public static bool EnsureRfeWeatherConfig(string gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            return false;
        }

        var fullGameDir = Path.GetFullPath(gameDir);
        var rfeDir = Path.Combine(fullGameDir, "Plugins", "RFE");
        if (!Directory.Exists(rfeDir))
        {
            return false;
        }

        var configDir = Path.Combine(rfeDir, "Config");
        var path = Path.Combine(configDir, "rfeweather.ini");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(configDir);
            File.WriteAllText(path, DefaultRfeWeatherIniContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return true;
        }

        var text = File.ReadAllText(path);
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!text.Contains("BroadcastPort", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*BroadcastPort\s*=\s*0\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            updates["BroadcastAddress"] = "127.0.0.1";
            updates["BroadcastPort"] = "1975";
        }

        // Disable RFEWeather.dll server-side version + visual-settings auto-kick (0 skips CheckClientVersionAndFX).
        if (!text.Contains("RFEWeatherMinimumVersion", StringComparison.OrdinalIgnoreCase) ||
            !System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*RFEWeatherMinimumVersion\s*=\s*0(?:\.0+f?)?\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            updates["RFEWeatherMinimumVersion"] = "0";
        }

        if (!text.Contains("RFEWeatherMinimumFXSettings", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*RFEWeatherMinimumFXSettings\s*=\s*[1-9]\d*\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            updates["RFEWeatherMinimumFXSettings"] = "0";
        }

        if (!text.Contains("RFEWeatherMinimumShadowSettings", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*RFEWeatherMinimumShadowSettings\s*=\s*[1-9]\d*\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            updates["RFEWeatherMinimumShadowSettings"] = "0";
        }

        if (updates.Count > 0)
        {
            new RfactorConfigManager().UpdateKeyValueLines(path, updates, quoteValues: false, targetSection: "[GENERAL]");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Ensures <c>Plugins/RFE/Config/RFETire.ini</c> disables <c>RFETire.dll</c>'s server-side version-check
    /// auto-DQ (<c>RFETireMinimumVersion = 0</c>) while preserving <c>BroadcastPort</c>, logging, and visual settings.
    /// </summary>
    public static bool EnsureRfeTireConfig(string gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            return false;
        }

        var fullGameDir = Path.GetFullPath(gameDir);
        var path = Path.Combine(fullGameDir, "Plugins", "RFE", "Config", "RFETire.ini");
        if (!File.Exists(path))
        {
            return false;
        }

        var text = File.ReadAllText(path);
        if (text.Contains("RFETireMinimumVersion", StringComparison.OrdinalIgnoreCase) &&
            System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*RFETireMinimumVersion\s*=\s*0(?:\.0+f?)?\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            return false;
        }

        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["RFETireMinimumVersion"] = "0"
        };
        new RfactorConfigManager().UpdateKeyValueLines(path, updates, quoteValues: false, targetSection: "[GENERAL]");
        return true;
    }

    private const string DefaultRfeWeatherIniContent =
        "# settings file for the RFE Weather plugin.\r\n\r\n" +
        "[GENERAL]\r\n" +
        "EnablePlugin = true\r\n" +
        "RFEWeatherMinimumVersion = 0\r\n" +
        "RFEWeatherMinimumShadowSettings = 0\r\n" +
        "RFEWeatherMinimumFXSettings = 0\r\n" +
        "use_quick_settings=false\r\n" +
        "quick weather=0\r\n" +
        "multi weather=0\r\n" +
        "pract weather=0\r\n" +
        "gprix weather=0\r\n" +
        "champ weather=0\r\n" +
        "RainVol = 1.0\r\n" +
        "CamVol = 0.7\r\n" +
        "BroadcastAddress = 127.0.0.1\r\n" +
        "BroadcastPort    = 1975\r\n\r\n" +
        "[Random Weather]\r\n" +
        "Average Rain = 0.0\r\n" +
        "Average Rain Intensity = 0.0\r\n" +
        "Average Day Temp  = 0.0\r\n\r\n" +
        "[Special settings]\r\n" +
        "RandomizerEnable = true\r\n" +
        "RandomizerUpdateInterval = 5.0\r\n" +
        "RandomizerConditionsVariation = 0.01\r\n" +
        "RandomizerTemperatureVariation = 0.1\r\n" +
        "RandomMinOnPathWetness = 0.0\r\n" +
        "RandomMaxOnPathWetness = 0.92\r\n" +
        "RandomMinOffPathWetness = 0.0\r\n" +
        "RandomMaxOffPathWetness = 0.96\r\n" +
        "RandomMinAmbientTemp = 10.0\r\n" +
        "RandomMaxAmbientTemp = 34.0\r\n" +
        "RandomMinTrackTemp = 12.0\r\n" +
        "RandomMaxTrackTemp = 42.0\r\n" +
        "RandomMinConditions = 0.0\r\n" +
        "RandomMaxConditions = 0.92\r\n" +
        "CarDampFactor = 2.23148148e-5\r\n" +
        "AmbDampFactor = 2.31481476475892e-6\r\n";

    /// <summary>
    /// Updates <c>multi weather</c> in <c>Plugins/RFE/Config/rfeweather.ini</c> (0=Sunny..6=Scripted).
    /// </summary>
    public void UpdateRfeWeatherIni(string gameDir, int multiWeather)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var path = Path.Combine(Path.GetFullPath(gameDir), "Plugins", "RFE", "Config", "rfeweather.ini");
        if (!File.Exists(path))
        {
            return;
        }

        var clamped = Math.Clamp(multiWeather, 0, 6);
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["multi weather"] = clamped.ToString()
        };
        UpdateKeyValueLines(path, updates, quoteValues: false, targetSection: "[GENERAL]");
    }

    public void UpdateMultiplayerIni(
        string gameDir,
        string profile,
        string? joinPassword = null,
        int? maxMpPlayers = null,
        int? portStart = null,
        int? queryPortStart = null,
        int? practice1Time = null,
        int? qualifyingTime = null,
        string? serverName = null,
        string? adminPassword = null,
        int? netConnectionType = null,
        int? upstreamRatedKbps = null,
        int? downstreamRatedKbps = null,
        int? maxDataPerClient = null,
        int? lessenRestrictions = null,
        bool disableLegacyMatchmakerPolling = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ValidateSingleName(profile, nameof(profile));

        var path = ResolveProfileFilePath(gameDir, profile, "Multiplayer.ini");

        var generalUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (netConnectionType.HasValue) generalUpdates["Net Connection Type"] = netConnectionType.Value.ToString();
        if (upstreamRatedKbps.HasValue) generalUpdates["Upstream Rated KBPS"] = upstreamRatedKbps.Value.ToString();
        if (downstreamRatedKbps.HasValue) generalUpdates["Downstream Rated KBPS"] = downstreamRatedKbps.Value.ToString();
        if (portStart.HasValue) generalUpdates["Port Start"] = portStart.Value.ToString();
        if (queryPortStart.HasValue) generalUpdates["Query Port Start"] = queryPortStart.Value.ToString();
        if (disableLegacyMatchmakerPolling)
        {
            generalUpdates["Buddy List Announce"] = "0";
            generalUpdates["Auto Join Chat Server"] = "0";
            generalUpdates["Live Updates"] = "0";
            generalUpdates["RaceCast Auto Login"] = "0";
        }

        var serverUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (joinPassword is not null) serverUpdates["Join Password"] = joinPassword;
        if (maxMpPlayers.HasValue) serverUpdates["Max MP Players"] = maxMpPlayers.Value.ToString();
        if (maxDataPerClient.HasValue) serverUpdates["Max Data Per Client"] = maxDataPerClient.Value.ToString();
        if (lessenRestrictions.HasValue) serverUpdates["Lessen Restrictions"] = lessenRestrictions.Value.ToString();
        if (practice1Time.HasValue) serverUpdates["Practice 1 Time"] = practice1Time.Value.ToString();
        if (qualifyingTime.HasValue) serverUpdates["Qualifying Time"] = qualifyingTime.Value.ToString();
        if (!string.IsNullOrWhiteSpace(serverName)) serverUpdates["Default Game Name"] = serverName.Trim();
        if (adminPassword is not null) serverUpdates["Admin Password"] = adminPassword;

        if (generalUpdates.Count > 0)
        {
            UpdateKeyValueLines(path, generalUpdates, quoteValues: true, targetSection: "[ Multiplayer General Options ]");
        }

        if (serverUpdates.Count > 0)
        {
            UpdateKeyValueLines(path, serverUpdates, quoteValues: true, targetSection: "[ Multiplayer Server Options ]");
        }
    }

    public void UpdatePlayerPlr(
        string gameDir,
        string profile,
        bool? recordReplays = null,
        int? multiFailureRate = null,
        int? multiTireWearMultiplier = null,
        int? multiFuelUsageMultiplier = null,
        string? gameDescription = null,
        int? multiRaceLaps = null,
        string? multiAllowedVehicles = null,
        int? multiDamageMultiplier = null,
        int? multiFlagRules = null,
        int? multiFormationLap = null,
        int? multiOpponents = null,
        int? aiStrength = null,
        int? aiAggression = null,
        bool? allowTractionControl = null,
        bool? allowAbs = null,
        bool? allowAutoClutch = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ValidateSingleName(profile, nameof(profile));

        var path = ResolveProfileFilePath(gameDir, profile, $"{profile}.plr");

        if (gameDescription is not null)
        {
            var driverUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Game Description"] = gameDescription
            };
            UpdateKeyValueLines(path, driverUpdates, quoteValues: true, targetSection: "[ DRIVER ]");
        }

        if (multiFailureRate.HasValue)
        {
            var mechUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MULTI Failure Rate"] = multiFailureRate.Value.ToString()
            };
            UpdateKeyValueLines(path, mechUpdates, quoteValues: true, targetSection: "[ Mechanical Failures ]");
        }

        var raceUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(multiAllowedVehicles)) raceUpdates["MULTI Allowed Vehicles"] = multiAllowedVehicles;
        if (multiOpponents.HasValue) raceUpdates["MULTI Opponents"] = multiOpponents.Value.ToString();
        if (multiFlagRules.HasValue) raceUpdates["MULTI Flag Rules"] = multiFlagRules.Value.ToString();
        if (multiFormationLap.HasValue) raceUpdates["MULTI Reconnaissance"] = multiFormationLap.Value.ToString();
        if (raceUpdates.Count > 0)
        {
            UpdateKeyValueLines(path, raceUpdates, quoteValues: true, targetSection: "[ Race Conditions ]");
        }

        var gameUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (recordReplays.HasValue) gameUpdates["Record Replays"] = recordReplays.Value ? "1" : "0";
        if (multiTireWearMultiplier.HasValue) gameUpdates["MULTI Tire Wear Multiplier"] = multiTireWearMultiplier.Value.ToString();
        if (multiDamageMultiplier.HasValue) gameUpdates["MULTI Damage Multiplier"] = multiDamageMultiplier.Value.ToString();
        if (aiStrength.HasValue) gameUpdates["AI Strength"] = aiStrength.Value.ToString();
        if (aiAggression.HasValue) gameUpdates["AI Aggression"] = aiAggression.Value.ToString();
        if (allowTractionControl.HasValue) gameUpdates["Allow Traction Control"] = allowTractionControl.Value ? "2" : "0";
        if (allowAbs.HasValue) gameUpdates["Allow Antilock Brakes"] = allowAbs.Value ? "2" : "0";
        if (allowAutoClutch.HasValue) gameUpdates["Allow Auto Clutch"] = allowAutoClutch.Value ? "1" : "0";
        if (multiFuelUsageMultiplier.HasValue) gameUpdates["MULTI Fuel Consumption Multiplier"] = multiFuelUsageMultiplier.Value.ToString();
        if (multiRaceLaps.HasValue) gameUpdates["MULTI Race Laps"] = multiRaceLaps.Value.ToString();

        if (gameUpdates.Count > 0)
        {
            UpdateKeyValueLines(path, gameUpdates, quoteValues: true, targetSection: "[ Game Options ]");
        }
    }

    public void UpdateDedicatedIni(
        string gameDir,
        string profile,
        string modName,
        int? maxClients = null,
        IEnumerable<string>? tracks = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ValidateSingleName(profile, nameof(profile));
        ValidateSingleName(modName, nameof(modName));

        var path = ResolveProfileFilePath(gameDir, profile, $"Dedicated{modName}.ini");
        var lines = File.Exists(path) ? ReadAllLinesLegacyAnsi(path).ToList() : new List<string>();

        if (maxClients.HasValue)
        {
            lines = UpsertSectionKey(lines, "SETTINGS", "MaxClients", maxClients.Value.ToString());
        }

        if (tracks is not null)
        {
            lines = ReplaceSectionLines(lines, "TRACKS", tracks.ToList());
        }

        WriteAllLinesLegacyAnsi(path, lines);
    }

    private static void UpdateRange(
        List<string> lines,
        int startInclusive,
        int endExclusive,
        Dictionary<string, string> remaining,
        bool quoteValues)
    {
        for (var i = startInclusive; i < endExclusive && remaining.Count > 0; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//") || trimmed.StartsWith(';') || IsSectionHeader(trimmed))
            {
                continue;
            }

            var eqIndex = line.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = line[..eqIndex].Trim();
            if (!remaining.TryGetValue(key, out var newValue))
            {
                continue;
            }

            var formattedValue = quoteValues ? $"\"{newValue}\"" : newValue;
            var commentIdx = FindCommentOutsideQuotes(line, eqIndex + 1);
            var trailingComment = commentIdx >= 0 ? " " + line[commentIdx..] : string.Empty;
            var leadingWhitespace = line[..(line.Length - line.TrimStart().Length)];
            lines[i] = $"{leadingWhitespace}{key}={formattedValue}{trailingComment}";
            remaining.Remove(key);
        }
    }

    private static string FormatKeyValue(string key, string value, bool quoteValues) =>
        quoteValues ? $"{key}=\"{value}\"" : $"{key}={value}";

    internal static int FindCommentOutsideQuotes(string text, int startIndex)
    {
        var inQuotes = false;
        for (var i = startIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes && ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsSectionHeader(string trimmedLine) =>
        trimmedLine.Length >= 2 && trimmedLine[0] == '[' && trimmedLine[^1] == ']';

    private static string NormalizeSectionName(string sectionHeader) =>
        sectionHeader.Trim().Trim('[', ']').Trim();

    private static bool HasAnySectionHeaders(List<string> lines) =>
        lines.Any(l => IsSectionHeader(l.Trim()));

    private static (int Start, int End) FindSectionBounds(List<string> lines, string normalizedTarget)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (!IsSectionHeader(trimmed))
            {
                continue;
            }

            if (string.Equals(NormalizeSectionName(trimmed), normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                var end = lines.Count;
                for (var j = i + 1; j < lines.Count; j++)
                {
                    if (IsSectionHeader(lines[j].Trim()))
                    {
                        end = j;
                        break;
                    }
                }

                return (i, end);
            }
        }

        return (-1, -1);
    }

    internal static void ValidateSingleName(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Contains('/')
            || value.Contains('\\')
            || value.Contains("..", StringComparison.Ordinal)
            || value.Contains(':')
            || value.Contains('\0')
            || value.Contains('"')
            || value.Contains('\r')
            || value.Contains('\n')
            || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(Path.GetFileName(value), value, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid name '{value}': path traversal or disallowed characters detected.", paramName);
        }
    }

    private static string ResolveProfileFilePath(string gameDir, string profile, string fileName)
    {
        var userDataDir = Path.GetFullPath(Path.Combine(Path.GetFullPath(gameDir), "UserData"));
        var userDataWithSep = userDataDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var profileDir = Path.GetFullPath(Path.Combine(userDataDir, profile));
        if (!profileDir.StartsWith(userDataWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Profile '{profile}' escapes UserData directory.", nameof(profile));
        }

        var profileWithSep = profileDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var filePath = Path.GetFullPath(Path.Combine(profileDir, fileName));
        if (!filePath.StartsWith(profileWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"File '{fileName}' escapes profile directory.", nameof(fileName));
        }

        return filePath;
    }

    internal static string[] ReadAllLinesLegacyAnsi(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length == 0)
        {
            return Array.Empty<string>();
        }

        string text;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }
        else if (OperatingSystem.IsWindows())
        {
            var charCount = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, null, 0);
            if (charCount > 0)
            {
                var chars = new char[charCount];
                MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, chars, charCount);
                text = new string(chars);
            }
            else
            {
                text = Encoding.Latin1.GetString(bytes);
            }
        }
        else
        {
            text = Encoding.Latin1.GetString(bytes);
        }

        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines.ToArray();
    }

    internal static void WriteAllLinesLegacyAnsi(string filePath, IEnumerable<string> lines)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var lineList = lines as IReadOnlyList<string> ?? lines.ToList();
        var content = lineList.Count == 0
            ? string.Empty
            : string.Join(Environment.NewLine, lineList) + Environment.NewLine;

        byte[] bytes;
        if (content.Length == 0)
        {
            bytes = Array.Empty<byte>();
        }
        else if (OperatingSystem.IsWindows())
        {
            var chars = content.ToCharArray();
            var byteCount = WideCharToMultiByte(CpAcp, 0, chars, chars.Length, null, 0, IntPtr.Zero, IntPtr.Zero);
            if (byteCount > 0)
            {
                bytes = new byte[byteCount];
                WideCharToMultiByte(CpAcp, 0, chars, chars.Length, bytes, byteCount, IntPtr.Zero, IntPtr.Zero);
            }
            else
            {
                bytes = Encoding.Latin1.GetBytes(content);
            }
        }
        else
        {
            bytes = Encoding.Latin1.GetBytes(content);
        }

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    private static List<string> UpsertSectionKey(List<string> lines, string sectionName, string key, string value)
    {
        var (sectionStart, sectionEnd) = FindSectionBounds(lines, sectionName);
        if (sectionStart < 0)
        {
            lines.Add($"[{sectionName}]");
            lines.Add($"{key}={value}");
            return lines;
        }

        for (var i = sectionStart + 1; i < sectionEnd; i++)
        {
            var eq = lines[i].IndexOf('=');
            if (eq > 0 && string.Equals(lines[i][..eq].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key}={value}";
                return lines;
            }
        }

        lines.Insert(sectionEnd, $"{key}={value}");
        return lines;
    }

    private static List<string> ReplaceSectionLines(List<string> lines, string sectionName, List<string> newEntries)
    {
        var (sectionStart, sectionEnd) = FindSectionBounds(lines, sectionName);
        if (sectionStart < 0)
        {
            lines.Add($"[{sectionName}]");
            lines.AddRange(newEntries);
            return lines;
        }

        lines.RemoveRange(sectionStart + 1, sectionEnd - (sectionStart + 1));
        lines.InsertRange(sectionStart + 1, newEntries);
        return lines;
    }
}
