namespace Rf1Launcher.Core.Profiles;

/// <summary>
/// Graphics and quality presets for newly created rFactor 1 driver profiles.
/// </summary>
public enum DriverProfilePreset
{
    /// <summary>Maximum FPS preset tuned for low-end / older PCs.</summary>
    Lowest = 0,

    /// <summary>Low graphics detail prioritizing smooth framerate.</summary>
    Low = 1,

    /// <summary>Balanced graphics quality and performance.</summary>
    Medium = 2,

    /// <summary>High visual fidelity with full 22-car grid visibility.</summary>
    High = 3,

    /// <summary>Maximum visual and audio fidelity across all settings.</summary>
    Ultra = 4,

    /// <summary>
    /// Authentic Alperen KISI defaults (exact graphics, camera, HUD, mirrors, audio,
    /// AI, and driving settings from the reference profile, with personal fields sanitized).
    /// </summary>
    AlperenKisiDefaults = 5
}

/// <summary>
/// Recommended root <c>Config.ini</c> (<c>[COMPONENTS]</c>) hardware-level graphics settings
/// corresponding to a <see cref="DriverProfilePreset"/>.
/// <para>
/// In rFactor 1, per-profile detail settings live in <c>UserData\&lt;Profile&gt;\&lt;Profile&gt;.plr</c>
/// (<c>[ Graphic Options ]</c> and <c>[ Sound Options ]</c>), whereas engine/DirectX-level settings
/// (<c>ShaderLevel</c>, <c>ObjDetail</c>, <c>TexDetail</c>, <c>FSAA</c>) live in the root <c>Config.ini</c>.
/// </para>
/// </summary>
public sealed record ConfigIniRecommendation(
    int ShaderLevel,
    int ObjDetail,
    int TexDetail,
    int Fsaa,
    string Notes,
    string NotesEn = "");

/// <summary>
/// Localized metadata describing a <see cref="DriverProfilePreset"/> for launcher UI presentation.
/// </summary>
public sealed record DriverProfilePresetInfo(
    DriverProfilePreset Preset,
    string DisplayName,
    string DisplayNameEn,
    string ShortSummary,
    string DetailedDescription,
    ConfigIniRecommendation ConfigRecommendation,
    string ShortSummaryEn = "",
    string DetailedDescriptionEn = "");

/// <summary>
/// Defines the exact <c>.plr</c> overrides, <c>Config.ini</c> recommendations, and localized descriptions
/// for all 6 supported <see cref="DriverProfilePreset"/> values.
/// </summary>
public static class DriverProfilePresets
{
    private static readonly IReadOnlyList<DriverProfilePresetInfo> AllDescriptions =
    [
        new(
            DriverProfilePreset.Lowest,
            DisplayName: "En Düşük (Maksimum FPS)",
            DisplayNameEn: "Lowest (Max FPS)",
            ShortSummary: "Eski veya düşük donanımlı bilgisayarlar için maksimum FPS odaklı ayarlar.",
            DetailedDescription: "Gölgeler, aynalar ve özel efektler kapatılır; pist/araç/doku detayı en düşüğe, görünür araç sayısı 10'a çekilir ve 60 FPS otomatik detay aktif edilir.",
            ConfigRecommendation: new ConfigIniRecommendation(
                ShaderLevel: 1,
                ObjDetail: 0,
                TexDetail: 0,
                Fsaa: 0,
                Notes: "DX7 shader, düşük obje/doku detayı, FSAA kapalı (Config.ini [COMPONENTS]).",
                NotesEn: "DX7 shader, low object/texture detail, FSAA off (Config.ini [COMPONENTS])."),
            ShortSummaryEn: "Maximum FPS preset tuned for older or low-end PCs.",
            DetailedDescriptionEn: "Disables shadows, mirrors, and special FX; lowers track/vehicle/texture detail to minimum, limits visible vehicles to 10, and enables 60 FPS auto-detail."),

        new(
            DriverProfilePreset.Low,
            DisplayName: "Düşük",
            DisplayNameEn: "Low",
            ShortSummary: "Yüksek akıcılık ve temel görsel kalite dengesi.",
            DetailedDescription: "Orta ayna açık, düşük gölgeler ve temel efektler ile 14 görünür araç; giriş seviyesi sistemlerde akıcı sürüş sağlar.",
            ConfigRecommendation: new ConfigIniRecommendation(
                ShaderLevel: 2,
                ObjDetail: 0,
                TexDetail: 0,
                Fsaa: 0,
                Notes: "DX8 shader, düşük obje/doku detayı, FSAA kapalı (Config.ini [COMPONENTS]).",
                NotesEn: "DX8 shader, low object/texture detail, FSAA off (Config.ini [COMPONENTS])."),
            ShortSummaryEn: "Smooth framerate with essential visual clarity.",
            DetailedDescriptionEn: "Enables center mirror, low shadows, basic effects, and 14 visible vehicles for smooth racing on entry-level hardware."),

        new(
            DriverProfilePreset.Medium,
            DisplayName: "Orta",
            DisplayNameEn: "Medium",
            ShortSummary: "Çoğu bilgisayar için dengeli performans ve görsellik.",
            DetailedDescription: "Orta seviye pist, araç, doku ve gölge detayları, 2x AF doku filtreleme ve 18 görünür araç ile dengeli deneyim sunar.",
            ConfigRecommendation: new ConfigIniRecommendation(
                ShaderLevel: 3,
                ObjDetail: 1,
                TexDetail: 1,
                Fsaa: 0,
                Notes: "DX9 shader, yüksek obje/doku detayı, FSAA kapalı (Config.ini [COMPONENTS]).",
                NotesEn: "DX9 shader, high object/texture detail, FSAA off (Config.ini [COMPONENTS])."),
            ShortSummaryEn: "Balanced performance and visuals for most PCs.",
            DetailedDescriptionEn: "Medium track, vehicle, texture, and shadow detail with 2x AF filtering and 18 visible vehicles for a balanced experience."),

        new(
            DriverProfilePreset.High,
            DisplayName: "Yüksek",
            DisplayNameEn: "High",
            ShortSummary: "Modern sistemler için yüksek görsel kalite ve tam 22 araçlık grid.",
            DetailedDescription: "Tam pist/araç/doku detayı, 8x AF filtreleme, yüksek gölgeler, ayna parçacıkları ve 22 görünür araç ile keskin görüntü.",
            ConfigRecommendation: new ConfigIniRecommendation(
                ShaderLevel: 3,
                ObjDetail: 1,
                TexDetail: 1,
                Fsaa: 32,
                Notes: "DX9 shader, yüksek obje/doku detayı, FSAA Level 1 (Config.ini [COMPONENTS]).",
                NotesEn: "DX9 shader, high object/texture detail, FSAA Level 1 (Config.ini [COMPONENTS])."),
            ShortSummaryEn: "High visual quality with a full 22-car grid for modern systems.",
            DetailedDescriptionEn: "Full track/player/texture detail, 8x AF filtering, high shadows, mirror particles, and 22 visible vehicles for sharp visuals."),

        new(
            DriverProfilePreset.Ultra,
            DisplayName: "Ultra (Maksimum Kalite)",
            DisplayNameEn: "Ultra (Max Fidelity)",
            ShortSummary: "Tüm görsel efektler ve detaylar en üst seviyede.",
            DetailedDescription: "Maksimum gölge/blur, 16x AF, sıkıştırılmamış dokular, merkez + yan aynalar, tam pit ekibi, 24 görünür araç ve 64 ses kanalı.",
            ConfigRecommendation: new ConfigIniRecommendation(
                ShaderLevel: 3,
                ObjDetail: 1,
                TexDetail: 1,
                Fsaa: 34,
                Notes: "DX9 shader, yüksek obje/doku detayı, FSAA Level 3 (Config.ini [COMPONENTS]).",
                NotesEn: "DX9 shader, high object/texture detail, FSAA Level 3 (Config.ini [COMPONENTS])."),
            ShortSummaryEn: "Every visual and audio setting pushed to maximum fidelity.",
            DetailedDescriptionEn: "Maximum shadows/blur, 16x AF, uncompressed textures, center + side mirrors, full pitcrew, 24 visible vehicles, and 64 sound channels."),

        new(
            DriverProfilePreset.AlperenKisiDefaults,
            DisplayName: "Varsayılan (Default)",
            DisplayNameEn: "Default",
            ShortSummary: "Önerilen varsayılan sürüş, kamera, HUD, ses ve grafik profili.",
            DetailedDescription: "Tam pist/doku detayı, 16x AF, maksimum gölge ve efektler, 20 görünür araç, 120 FPS otomatik detay ve önerilen tüm HUD/kamera/ses/sürüş ayarları.",
            ConfigRecommendation: new ConfigIniRecommendation(
                ShaderLevel: 3,
                ObjDetail: 1,
                TexDetail: 1,
                Fsaa: 34,
                Notes: "DX9 shader, yüksek obje/doku detayı, FSAA Level 3 — varsayılan referans Config.ini değerleri.",
                NotesEn: "DX9 shader, high object/texture detail, FSAA Level 3 — default reference Config.ini values."),
            ShortSummaryEn: "Recommended default driving, camera, HUD, audio, and graphics profile.",
            DetailedDescriptionEn: "Full track/texture detail, 16x AF, maximum shadows and FX, 20 visible vehicles, 120 FPS auto-detail, and all recommended HUD, camera, audio, and driving settings.")
    ];

    private static readonly IReadOnlyDictionary<DriverProfilePreset, DriverProfilePresetInfo> DescriptionsByPreset =
        AllDescriptions.ToDictionary(d => d.Preset);

    /// <summary>
    /// Returns localized descriptions for all 6 presets in display order.
    /// </summary>
    public static IReadOnlyList<DriverProfilePresetInfo> GetAllDescriptions() => AllDescriptions;

    /// <summary>
    /// Returns localized metadata for a single preset.
    /// </summary>
    public static DriverProfilePresetInfo GetInfo(DriverProfilePreset preset)
    {
        if (!DescriptionsByPreset.TryGetValue(preset, out var info))
        {
            throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported driver profile preset.");
        }

        return info;
    }

    /// <summary>
    /// Returns <c>[ Graphic Options ]</c> overrides to apply on top of the sanitized base <c>.plr</c> template.
    /// <see cref="DriverProfilePreset.AlperenKisiDefaults"/> returns an empty dictionary so the exact
    /// Alperen KISI graphics settings in the base template are preserved untouched.
    /// </summary>
    public static IReadOnlyDictionary<string, string> GetGraphicOptionOverrides(DriverProfilePreset preset) =>
        preset switch
        {
            DriverProfilePreset.Lowest => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "0",
                ["Player Detail"] = "0",
                ["Opponent Detail"] = "0",
                ["Texture Detail"] = "0",
                ["Texture Filter"] = "0",
                ["Special FX"] = "0",
                ["Shadows"] = "0",
                ["Shadow Blur"] = "0",
                ["Shadows In TV Cockpit"] = "0",
                ["Pitcrew Detail"] = "0",
                ["Max Visible Vehicles"] = "10",
                ["Rearview"] = "0",
                ["Rearview Particles"] = "0",
                ["Rearview Cull"] = "1",
                ["Load Opponent Cockpits"] = "0",
                ["Garage Detail"] = "0.05000",
                ["Auto Detail Framerate"] = "60",
                ["Max Headlights"] = "2",
                ["Headlights On Cars"] = "0",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "0",
                ["Low Detail UI"] = "1",
                ["Groove"] = "0",
                ["Engine Emitter Flow"] = "0",
                ["Tire Emitter Flow"] = "0",
                ["Spark Flow"] = "0"
            },

            DriverProfilePreset.Low => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "1",
                ["Player Detail"] = "1",
                ["Opponent Detail"] = "1",
                ["Texture Detail"] = "1",
                ["Texture Filter"] = "1",
                ["Special FX"] = "1",
                ["Shadows"] = "1",
                ["Shadow Blur"] = "0",
                ["Shadows In TV Cockpit"] = "0",
                ["Pitcrew Detail"] = "0",
                ["Max Visible Vehicles"] = "14",
                ["Rearview"] = "2",
                ["Rearview Particles"] = "0",
                ["Rearview Cull"] = "1",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "0.15000",
                ["Auto Detail Framerate"] = "60",
                ["Max Headlights"] = "4",
                ["Headlights On Cars"] = "0",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "0",
                ["Low Detail UI"] = "1",
                ["Groove"] = "1",
                ["Engine Emitter Flow"] = "0",
                ["Tire Emitter Flow"] = "0",
                ["Spark Flow"] = "0"
            },

            DriverProfilePreset.Medium => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "2",
                ["Player Detail"] = "2",
                ["Opponent Detail"] = "2",
                ["Texture Detail"] = "2",
                ["Texture Filter"] = "2",
                ["Special FX"] = "2",
                ["Shadows"] = "2",
                ["Shadow Blur"] = "1",
                ["Shadows In TV Cockpit"] = "1",
                ["Pitcrew Detail"] = "1",
                ["Max Visible Vehicles"] = "18",
                ["Rearview"] = "2",
                ["Rearview Particles"] = "0",
                ["Rearview Cull"] = "1",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "0.35000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "6",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "1",
                ["Low Detail UI"] = "0",
                ["Groove"] = "1",
                ["Engine Emitter Flow"] = "0",
                ["Tire Emitter Flow"] = "0",
                ["Spark Flow"] = "0"
            },

            DriverProfilePreset.High => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "3",
                ["Player Detail"] = "3",
                ["Opponent Detail"] = "2",
                ["Texture Detail"] = "3",
                ["Texture Filter"] = "4",
                ["Special FX"] = "3",
                ["Shadows"] = "3",
                ["Shadow Blur"] = "2",
                ["Shadows In TV Cockpit"] = "1",
                ["Pitcrew Detail"] = "1",
                ["Max Visible Vehicles"] = "22",
                ["Rearview"] = "2",
                ["Rearview Particles"] = "1",
                ["Rearview Cull"] = "1",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "0.60000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "10",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "1",
                ["UI Background Animation"] = "1",
                ["Low Detail UI"] = "0",
                ["Groove"] = "1",
                ["Engine Emitter Flow"] = "1",
                ["Tire Emitter Flow"] = "1",
                ["Spark Flow"] = "1"
            },

            DriverProfilePreset.Ultra => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Track Detail"] = "3",
                ["Player Detail"] = "3",
                ["Opponent Detail"] = "3",
                ["Texture Detail"] = "3",
                ["Texture Filter"] = "5",
                ["Special FX"] = "4",
                ["Shadows"] = "4",
                ["Shadow Blur"] = "3",
                ["Shadows In TV Cockpit"] = "1",
                ["Pitcrew Detail"] = "2",
                ["Max Visible Vehicles"] = "24",
                ["Rearview"] = "1",
                ["Rearview Particles"] = "1",
                ["Rearview Cull"] = "0",
                ["Load Opponent Cockpits"] = "1",
                ["Garage Detail"] = "1.00000",
                ["Auto Detail Framerate"] = "0",
                ["Max Headlights"] = "16",
                ["Headlights On Cars"] = "1",
                ["Compressed Textures"] = "0",
                ["UI Background Animation"] = "1",
                ["Low Detail UI"] = "0",
                ["Groove"] = "1",
                ["Engine Emitter Flow"] = "1",
                ["Tire Emitter Flow"] = "1",
                ["Spark Flow"] = "3"
            },

            DriverProfilePreset.AlperenKisiDefaults => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),

            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported driver profile preset.")
        };

    /// <summary>
    /// Returns <c>[ Sound Options ]</c> overrides for the given preset.
    /// </summary>
    public static IReadOnlyDictionary<string, string> GetSoundOptionOverrides(DriverProfilePreset preset) =>
        preset switch
        {
            DriverProfilePreset.Lowest => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "16",
                ["Sound Detail"] = "0"
            },

            DriverProfilePreset.Low => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "24",
                ["Sound Detail"] = "1"
            },

            DriverProfilePreset.Medium => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "32",
                ["Sound Detail"] = "2"
            },

            DriverProfilePreset.High => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "32",
                ["Sound Detail"] = "2"
            },

            DriverProfilePreset.Ultra => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Maximum Effects"] = "64",
                ["Sound Detail"] = "2"
            },

            DriverProfilePreset.AlperenKisiDefaults => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),

            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported driver profile preset.")
        };
}
