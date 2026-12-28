using System.Globalization;
using System.Text.RegularExpressions;

namespace Rf1Launcher.Core.Profiles;

public sealed record ControllerBindingEntry(
    string IniKey,
    string LabelTr,
    string LabelEn,
    string GroupTr,
    string GroupEn,
    int DeviceId,
    int InputCode)
{
    public bool IsUnassigned => DeviceId == 0 && InputCode == 89;
    public string RawValue => $"({DeviceId}, {InputCode})";
}

public sealed record ControllerSensitivitySettings(
    bool IniExists,
    double SpeedSensitiveSteering, // 0..1
    int SteeringWheelRange,        // degrees (e.g. 270, 360, 540, 900)
    double KeyboardSteering,       // 0..1
    double KeyboardThrottle,       // 0..1
    double KeyboardBrake,          // 0..1
    double KeyboardClutch,         // 0..1
    double AxisXSensitivity,       // 0..1 (0.5 = linear)
    double AxisXDeadZone,          // 0..0.5
    double AxisYSensitivity,       // 0..1
    double AxisYDeadZone,          // 0..0.5
    double AxisZSensitivity,       // 0..1
    double AxisZDeadZone,          // 0..0.5
    double AxisRzSensitivity,      // 0..1
    double AxisRzDeadZone);        // 0..0.5

/// <summary>
/// Lossless reader/writer for rFactor 1 <c>UserData\&lt;Driver&gt;\Controller.ini</c> <c>[ Input ]</c> bindings.
/// </summary>
public sealed partial class ControllerBindingsService
{
    [GeneratedRegex(@"^\(\s*(?<dev>-?\d+)\s*,\s*(?<code>-?\d+)\s*\)$", RegexOptions.CultureInvariant)]
    private static partial Regex BindingTupleRegex();

    private static readonly (string Key, string LabelTr, string LabelEn, string GroupTr, string GroupEn)[] CuratedBindings =
    [
        ("Control - Accelerate", "Gaz", "Throttle / Accelerate", "Sürüş", "Driving"),
        ("Control - Brake", "Fren", "Brake", "Sürüş", "Driving"),
        ("Control - Steer Left", "Sola Dön", "Steer Left", "Sürüş", "Driving"),
        ("Control - Steer Right", "Sağa Dön", "Steer Right", "Sürüş", "Driving"),
        ("Control - Shift Up", "Vites Yükselt", "Shift Up", "Sürüş", "Driving"),
        ("Control - Shift Down", "Vites Düşür", "Shift Down", "Sürüş", "Driving"),
        ("Control - Clutch In", "Debriyaj", "Clutch", "Sürüş", "Driving"),
        ("Control - Neutral", "Boş Vites", "Neutral", "Sürüş", "Driving"),

        ("Control - Speed Limiter", "Pit Hız Sınırlayıcı", "Pit Speed Limiter", "Yarış & Pit", "Race & Pit"),
        ("Control - Pit Request", "Pit İsteği", "Pit Request", "Yarış & Pit", "Race & Pit"),
        ("Control - Pit Menu Up", "LCD / Pit Menüsü Yukarı", "LCD / Pit Menu Up", "Yarış & Pit", "Race & Pit"),
        ("Control - Pit Menu Down", "LCD / Pit Menüsü Aşağı", "LCD / Pit Menu Down", "Yarış & Pit", "Race & Pit"),
        ("Control - Pit Menu Inc", "LCD / Pit Menüsü Artır (+)", "LCD / Pit Menu Increase (+)", "Yarış & Pit", "Race & Pit"),
        ("Control - Pit Menu Dec", "LCD / Pit Menüsü Azalt (-)", "LCD / Pit Menu Decrease (-)", "Yarış & Pit", "Race & Pit"),
        ("Control - Launch Control", "Kalkış Kontrolü", "Launch Control", "Yarış & Pit", "Race & Pit"),
        ("Control - TCOverride", "TC Geçersiz Kıl", "TC Override", "Yarış & Pit", "Race & Pit"),
        ("Control - Bias Forward", "Fren Dengesi İleri", "Brake Bias Forward", "Yarış & Pit", "Race & Pit"),
        ("Control - Bias Rearward", "Fren Dengesi Geri", "Brake Bias Rearward", "Yarış & Pit", "Race & Pit"),

        ("Control - Look Left", "Sola Bak", "Look Left", "Kamera & Arayüz", "Camera & HUD"),
        ("Control - Look Right", "Sağa Bak", "Look Right", "Kamera & Arayüz", "Camera & HUD"),
        ("Control - Rear Look", "Geriye Bak", "Rear Look", "Kamera & Arayüz", "Camera & HUD"),
        ("Control - Toggle Mirror", "Ayna Aç / Kapa", "Toggle Mirror", "Kamera & Arayüz", "Camera & HUD"),
        ("Control - Display Mode", "Ekran / LCD Modu", "Display / LCD Mode", "Kamera & Arayüz", "Camera & HUD"),
        ("Control - Cycle HUD MFDs", "LCD / HUD Sayfası Değiştir", "Cycle LCD / HUD MFDs", "Kamera & Arayüz", "Camera & HUD"),
        ("Control - Realtime Chat", "Oyun İçi Sohbet", "Realtime Chat", "Kamera & Arayüz", "Camera & HUD")
    ];

    private static readonly Dictionary<int, string> DikKeyNames = new()
    {
        [1] = "ESC",
        [2] = "1", [3] = "2", [4] = "3", [5] = "4", [6] = "5", [7] = "6", [8] = "7", [9] = "8", [10] = "9", [11] = "0",
        [12] = "-", [13] = "=", [14] = "Backspace", [15] = "Tab",
        [16] = "Q", [17] = "W", [18] = "E", [19] = "R", [20] = "T", [21] = "Y", [22] = "U", [23] = "I", [24] = "O", [25] = "P",
        [26] = "[", [27] = "]", [28] = "Enter", [29] = "Left Ctrl",
        [30] = "A", [31] = "S", [32] = "D", [33] = "F", [34] = "G", [35] = "H", [36] = "J", [37] = "K", [38] = "L",
        [39] = ";", [40] = "'", [41] = "`", [42] = "Left Shift", [43] = "\\",
        [44] = "Z", [45] = "X", [46] = "C", [47] = "V", [48] = "B", [49] = "N", [50] = "M",
        [51] = ",", [52] = ".", [53] = "/", [54] = "Right Shift", [55] = "Num *", [56] = "Left Alt", [57] = "Space",
        [58] = "CapsLock",
        [59] = "F1", [60] = "F2", [61] = "F3", [62] = "F4", [63] = "F5", [64] = "F6", [65] = "F7", [66] = "F8", [67] = "F9", [68] = "F10",
        [71] = "Num 7", [72] = "Num 8", [73] = "Num 9", [74] = "Num -", [75] = "Num 4", [76] = "Num 5", [77] = "Num 6",
        [78] = "Num +", [79] = "Num 1", [80] = "Num 2", [81] = "Num 3", [82] = "Num 0", [83] = "Num .",
        [87] = "F11", [88] = "F12",
        [156] = "Num Enter", [157] = "Right Ctrl", [181] = "Num /", [184] = "Right Alt",
        [199] = "Home", [200] = "↑ (Up)", [201] = "PageUp", [203] = "← (Left)", [205] = "→ (Right)",
        [207] = "End", [208] = "↓ (Down)", [209] = "PageDown", [210] = "Insert", [211] = "Delete"
    };

    public static string ResolveControllerIniPath(string gameDir, string? profileName)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || string.IsNullOrWhiteSpace(profileName))
        {
            return string.Empty;
        }

        return Path.Combine(gameDir, "UserData", profileName.Trim(), "Controller.ini");
    }

    public (bool Exists, string IniPath, IReadOnlyList<ControllerBindingEntry> Bindings) ReadBindings(string gameDir, string profileName)
    {
        var iniPath = ResolveControllerIniPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(iniPath) || !File.Exists(iniPath))
        {
            return (false, iniPath, Array.Empty<ControllerBindingEntry>());
        }

        var map = ReadInputSection(iniPath);
        var list = new List<ControllerBindingEntry>(CuratedBindings.Length);

        foreach (var item in CuratedBindings)
        {
            var (dev, code) = (0, 89);
            if (map.TryGetValue(item.Key, out var raw))
            {
                var match = BindingTupleRegex().Match(raw.Trim());
                if (match.Success &&
                    int.TryParse(match.Groups["dev"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) &&
                    int.TryParse(match.Groups["code"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c))
                {
                    dev = d;
                    code = c;
                }
            }

            list.Add(new ControllerBindingEntry(item.Key, item.LabelTr, item.LabelEn, item.GroupTr, item.GroupEn, dev, code));
        }

        return (true, iniPath, list);
    }

    public void UpdateBinding(string gameDir, string profileName, string iniKey, int deviceId, int inputCode)
    {
        var iniPath = ResolveControllerIniPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(iniPath) || !File.Exists(iniPath))
        {
            throw new FileNotFoundException("Controller.ini not found.", iniPath);
        }

        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(iniPath).ToList();
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [iniKey] = $"({deviceId}, {inputCode})"
        };

        ProfileIniCodec.UpdateKeysInSection(lines, "[ Input ]", updates, quoteValues: true, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(iniPath, lines);
    }

    public static string FormatBinding(int deviceId, int inputCode, bool english)
    {
        if (deviceId == 0 && inputCode == 89)
        {
            return english ? "Unassigned" : "Atanmamış";
        }

        if (deviceId == 0)
        {
            var keyName = DikKeyNames.TryGetValue(inputCode, out var name)
                ? name
                : $"DIK #{inputCode}";
            return english ? $"Keyboard: {keyName}" : $"Klavye: {keyName}";
        }

        if (inputCode is >= 70 and <= 73)
        {
            var pov = inputCode switch
            {
                70 => english ? "POV Up" : "POV Yukarı",
                71 => english ? "POV Left" : "POV Sol",
                72 => english ? "POV Down" : "POV Aşağı",
                73 => english ? "POV Right" : "POV Sağ",
                _ => $"POV #{inputCode}"
            };
            return $"Joy {deviceId} • {pov}";
        }

        return english
            ? $"Joy {deviceId} • Input #{inputCode}"
            : $"Joy {deviceId} • Giriş #{inputCode}";
    }

    private static Dictionary<string, string> ReadInputSection(string filePath) =>
        ReadSection(filePath, "Input");

    public ControllerSensitivitySettings ReadSensitivity(string gameDir, string profileName)
    {
        var iniPath = ResolveControllerIniPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(iniPath) || !File.Exists(iniPath))
        {
            return new ControllerSensitivitySettings(
                IniExists: false,
                SpeedSensitiveSteering: 0.2,
                SteeringWheelRange: 270,
                KeyboardSteering: 0.2,
                KeyboardThrottle: 0.5,
                KeyboardBrake: 0.5,
                KeyboardClutch: 0.2,
                AxisXSensitivity: 0.5,
                AxisXDeadZone: 0.0,
                AxisYSensitivity: 0.5,
                AxisYDeadZone: 0.0,
                AxisZSensitivity: 0.5,
                AxisZDeadZone: 0.0,
                AxisRzSensitivity: 0.5,
                AxisRzDeadZone: 0.0);
        }

        var general = ReadSection(iniPath, "General Controls");
        var joy = ReadSection(iniPath, "Joystick");

        return new ControllerSensitivitySettings(
            IniExists: true,
            SpeedSensitiveSteering: ParseDouble(general, "Speed Sensitive Steering", 0.2, 0.0, 1.0),
            SteeringWheelRange: (int)Math.Round(ParseDouble(general, "Steering Wheel Range", 270, 90, 1080)),
            KeyboardSteering: ParseDouble(general, "Keyboard Steering", 0.2, 0.0, 1.0),
            KeyboardThrottle: ParseDouble(general, "Keyboard Throttle", 0.5, 0.0, 1.0),
            KeyboardBrake: ParseDouble(general, "Keyboard Brake", 0.5, 0.0, 1.0),
            KeyboardClutch: ParseDouble(general, "Keyboard Clutch", 0.2, 0.0, 1.0),
            AxisXSensitivity: ParseDouble(joy, "Axis [00, 00] Sensitivity", 0.5, 0.0, 1.0),
            AxisXDeadZone: ParseDouble(joy, "Axis [00, 00] Dead Zone", 0.0, 0.0, 0.5),
            AxisYSensitivity: ParseDouble(joy, "Axis [00, 01] Sensitivity", 0.5, 0.0, 1.0),
            AxisYDeadZone: ParseDouble(joy, "Axis [00, 01] Dead Zone", 0.0, 0.0, 0.5),
            AxisZSensitivity: ParseDouble(joy, "Axis [00, 02] Sensitivity", 0.5, 0.0, 1.0),
            AxisZDeadZone: ParseDouble(joy, "Axis [00, 02] Dead Zone", 0.0, 0.0, 0.5),
            AxisRzSensitivity: ParseDouble(joy, "Axis [00, 05] Sensitivity", 0.5, 0.0, 1.0),
            AxisRzDeadZone: ParseDouble(joy, "Axis [00, 05] Dead Zone", 0.0, 0.0, 0.5));
    }

    public void WriteSensitivity(string gameDir, string profileName, ControllerSensitivitySettings settings)
    {
        var iniPath = ResolveControllerIniPath(gameDir, profileName);
        if (string.IsNullOrWhiteSpace(iniPath) || !File.Exists(iniPath))
        {
            throw new FileNotFoundException("Controller.ini not found.", iniPath);
        }

        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(iniPath).ToList();

        var generalUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Speed Sensitive Steering"] = FormatF5(settings.SpeedSensitiveSteering, 0.0, 1.0),
            ["Steering Wheel Range"] = Math.Clamp(settings.SteeringWheelRange, 90, 1080).ToString(CultureInfo.InvariantCulture),
            ["Keyboard Steering"] = FormatF5(settings.KeyboardSteering, 0.0, 1.0),
            ["Keyboard Throttle"] = FormatF5(settings.KeyboardThrottle, 0.0, 1.0),
            ["Keyboard Brake"] = FormatF5(settings.KeyboardBrake, 0.0, 1.0),
            ["Keyboard Clutch"] = FormatF5(settings.KeyboardClutch, 0.0, 1.0)
        };

        var joyUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Axis [00, 00] Sensitivity"] = FormatF5(settings.AxisXSensitivity, 0.0, 1.0),
            ["Axis [00, 00] Dead Zone"] = FormatF5(settings.AxisXDeadZone, 0.0, 0.5),
            ["Axis [00, 01] Sensitivity"] = FormatF5(settings.AxisYSensitivity, 0.0, 1.0),
            ["Axis [00, 01] Dead Zone"] = FormatF5(settings.AxisYDeadZone, 0.0, 0.5),
            ["Axis [00, 02] Sensitivity"] = FormatF5(settings.AxisZSensitivity, 0.0, 1.0),
            ["Axis [00, 02] Dead Zone"] = FormatF5(settings.AxisZDeadZone, 0.0, 0.5),
            ["Axis [00, 05] Sensitivity"] = FormatF5(settings.AxisRzSensitivity, 0.0, 1.0),
            ["Axis [00, 05] Dead Zone"] = FormatF5(settings.AxisRzDeadZone, 0.0, 0.5)
        };

        ProfileIniCodec.UpdateKeysInSection(lines, "[ General Controls ]", generalUpdates, quoteValues: true, insertMissing: true);
        ProfileIniCodec.UpdateKeysInSection(lines, "[ Joystick ]", joyUpdates, quoteValues: true, insertMissing: true);
        ProfileIniCodec.WriteAllLinesLegacyAnsiCrlf(iniPath, lines);
    }

    private static string FormatF5(double value, double min, double max) =>
        Math.Clamp(value, min, max).ToString("F5", CultureInfo.InvariantCulture);

    private static double ParseDouble(IReadOnlyDictionary<string, string> values, string key, double fallback, double min, double max)
    {
        if (values.TryGetValue(key, out var raw) &&
            double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return Math.Clamp(parsed, min, max);
        }

        return fallback;
    }

    private static Dictionary<string, string> ReadSection(string filePath, string sectionName)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = ProfileIniCodec.ReadAllLinesLegacyAnsi(filePath);
        var normalizedTarget = ProfileIniCodec.NormalizeSectionName(sectionName);
        var inSection = false;

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            if (ProfileIniCodec.IsSectionHeader(trimmed))
            {
                var current = ProfileIniCodec.NormalizeSectionName(trimmed);
                if (inSection)
                {
                    break;
                }

                inSection = string.Equals(current, normalizedTarget, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inSection && ProfileIniCodec.TryReadKeyValue(rawLine, out var key, out var val))
            {
                result[key] = val;
            }
        }

        return result;
    }
}
