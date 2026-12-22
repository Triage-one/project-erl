using System.Buffers.Binary;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Vault;

namespace Rf1Launcher.Tests.TestSupport;

/// <summary>
/// Creates an isolated temporary rFactor 1 mock game directory, vault directory, and Ed25519 keypair
/// for deterministic integration and unit tests.
/// </summary>
public sealed class MockGameFixture : IDisposable
{
    public string RootDir { get; }
    public string GameDir { get; }
    public string VaultDir { get; }
    public string AuditDir { get; }
    public Ed25519KeyPair KeyPair { get; }

    public MockGameFixture(bool includeDxvkD3d9 = false, bool largeAddressAware = false)
    {
        RootDir = Path.Combine(Path.GetTempPath(), "Rf1LauncherTests_" + Guid.NewGuid().ToString("N"));
        GameDir = Path.Combine(RootDir, "rFactor");
        VaultDir = Path.Combine(RootDir, "vault");
        AuditDir = Path.Combine(RootDir, "AuditLogs");
        KeyPair = Ed25519CryptoService.GenerateKeyPair();

        Directory.CreateDirectory(GameDir);
        Directory.CreateDirectory(VaultDir);
        Directory.CreateDirectory(AuditDir);

        // Core binaries (minimal valid 32-bit x86 PE)
        WriteMinimalX86Pe(Path.Combine(GameDir, "rFactor.exe"), largeAddressAware);
        WriteMinimalX86Pe(Path.Combine(GameDir, "rFactor Dedicated.exe"), largeAddressAware);

        // Standard root DLLs
        WriteText(Path.Combine(GameDir, "binkw32.dll"), "mock-binkw32");
        if (includeDxvkD3d9)
        {
            WriteText(Path.Combine(GameDir, "d3d9.dll"), "mock-dxvk-d3d9-v1");
        }

        // Mod & physics files
        WriteText(Path.Combine(GameDir, "rFm", "F1_Challenge_99_02.rfm"), "Mod Name = F1 Challenge 99-02\r\n");
        WriteText(Path.Combine(GameDir, "GameData", "Vehicles", "F1_2002", "F1_2002.tbc"), "[COMPOUND]\r\nDryLatLong=(1.5,1.5)\r\n");
        WriteText(Path.Combine(GameDir, "GameData", "Vehicles", "F1_2002", "Williams", "FW24.hdv"), "[GENERAL]\r\nMass=600.0\r\n");
        WriteText(Path.Combine(GameDir, "GameData", "Vehicles", "F1_2002", "Williams", "F1_2002_Std_engine.ini"), "MaxRPM=18500\r\n");
        WriteText(Path.Combine(GameDir, "GameData", "Vehicles", "F1_2002", "Williams", "FW24_01.veh"), "DefaultLivery=\"FW24_01.dds\"\r\n");
        WriteText(Path.Combine(GameDir, "GameData", "Vehicles", "F1_2002", "Williams", "FW24.mas"), "mock-mas-archive");
        WriteText(Path.Combine(GameDir, "GameData", "Locations", "Melbourne", "Melbourne.gdb"), "Melbourne\r\n{\r\n  TrackName = Melbourne\r\n}\r\n");

        // Plugins & benign RFE log
        WriteText(Path.Combine(GameDir, "Plugins", "RFE", "RFE.dll"), "mock-rfe-plugin-dll");
        WriteText(Path.Combine(GameDir, "Plugins", "RFE", "Config", "RFE.ini"), "[General]\r\nEnabled=1\r\n");
        WriteText(Path.Combine(GameDir, "Plugins", "RFE", "Log", "RFETire", "session.txt"), "tire log entry\r\n");

        // UserData profile & ReplayFridge
        WriteText(Path.Combine(GameDir, "UserData", "TestDriver", "TestDriver.plr"),
            "// Player profile\r\nMULTI Failure Rate=\"0\"\r\nMULTI Tire Wear Multiplier=\"2\"\r\n");
        WriteText(Path.Combine(GameDir, "UserData", "TestDriver", "Multiplayer.ini"),
            "// Multiplayer settings\r\nJoin Password=\"initial\"\r\nMax MP Players=\"16\"\r\n");
        Directory.CreateDirectory(Path.Combine(GameDir, "ReplayFridge", "Replays"));
    }

    public Task<VaultMetadata> InitializeVaultAsync(bool overwrite = false)
    {
        var vault = new ProtectedVaultService();
        return vault.InitializeBaselineAsync(GameDir, VaultDir, overwrite);
    }

    public Task<ManifestBuildResult> BuildAndSignManifestAsync(bool allowLargeAddressAware = false)
    {
        var options = new ManifestBuildOptions(
            GameDir: GameDir,
            ModId: "F1_Challenge_1999_2002_v2",
            AllowLargeAddressAware: allowLargeAddressAware);

        return new ManifestBuilder().BuildAndSignAsync(options, KeyPair.PrivateSeed, KeyPair.PublicKey);
    }

    public static void WriteText(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(path, content);
    }

    /// <summary>
    /// Writes a minimal valid 32-bit x86 PE header (DOS MZ + PE\0\0 + COFF Machine 0x014C).
    /// </summary>
    public static void WriteMinimalX86Pe(string path, bool largeAddressAware = false)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var bytes = new byte[0x100];
        // DOS "MZ"
        bytes[0] = 0x4D;
        bytes[1] = 0x5A;
        // e_lfanew = 0x80
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3C, 4), 0x80);
        // "PE\0\0"
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x80, 4), 0x00004550);
        // Machine = 0x014C (x86)
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x84, 2), 0x014C);
        // Characteristics: 0x0102 (EXECUTABLE_IMAGE | 32BIT_MACHINE) + optional 0x0020 (LARGE_ADDRESS_AWARE)
        ushort characteristics = largeAddressAware ? (ushort)0x0122 : (ushort)0x0102;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x80 + 22, 2), characteristics);

        File.WriteAllBytes(path, bytes);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDir))
            {
                Directory.Delete(RootDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
