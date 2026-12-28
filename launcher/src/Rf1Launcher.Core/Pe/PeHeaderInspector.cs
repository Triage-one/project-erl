using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Rf1Launcher.Core.Pe;

/// <summary>
/// Result of inspecting a Windows PE executable header and computing its SHA-256 digest.
/// </summary>
public sealed record PeInspectionResult(
    bool IsValidPe,
    ushort Machine,
    bool Is32BitX86,
    bool IsLargeAddressAware,
    ushort Characteristics,
    long FileSize,
    string Sha256);

/// <summary>
/// Inspects Windows PE headers for architecture (x86 0x014C) and IMAGE_FILE_LARGE_ADDRESS_AWARE (0x0020).
/// </summary>
public static class PeHeaderInspector
{
    public const ushort MachineX86 = 0x014C;
    public const ushort LargeAddressAwareFlag = 0x0020;

    private const ushort DosSignature = 0x5A4D; // "MZ"
    private const uint PeSignature = 0x00004550; // "PE\0\0"
    private const int ElfanewOffset = 0x3C;

    /// <summary>
    /// Inspects the PE header and computes the SHA-256 hash of the specified file.
    /// </summary>
    public static async Task<PeInspectionResult> InspectFileAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await InspectStreamAsync(stream, precomputedSha256: null, ct);
    }

    /// <summary>
    /// Inspects the PE header from an already-open seekable <see cref="Stream"/> (zero-TOCTOU)
    /// and optionally reuses a precomputed SHA-256 digest.
    /// </summary>
    public static async Task<PeInspectionResult> InspectStreamAsync(
        Stream stream,
        byte[]? precomputedSha256 = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek)
        {
            throw new ArgumentException("Stream must be seekable for PE inspection.", nameof(stream));
        }

        var fileSize = stream.Length;
        byte[] hashBytes;
        if (precomputedSha256 is not null)
        {
            hashBytes = precomputedSha256;
        }
        else
        {
            stream.Position = 0;
            hashBytes = await SHA256.HashDataAsync(stream, ct);
        }

        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();

        // Read DOS header (0x40 bytes) to locate e_lfanew, then read the 24-byte PE + COFF header
        if (fileSize < 0x40)
        {
            return InvalidPeResult(fileSize, sha256);
        }

        var dosHeader = new byte[0x40];
        stream.Position = 0;
        if (!await ReadExactAsync(stream, dosHeader, ct))
        {
            return InvalidPeResult(fileSize, sha256);
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(dosHeader.AsSpan(0, 2)) != DosSignature)
        {
            return InvalidPeResult(fileSize, sha256);
        }

        var eLfanew = BinaryPrimitives.ReadInt32LittleEndian(dosHeader.AsSpan(ElfanewOffset, 4));
        if (eLfanew < 0 || eLfanew > fileSize - 24)
        {
            return InvalidPeResult(fileSize, sha256);
        }

        var peCoffHeader = new byte[24];
        stream.Position = eLfanew;
        if (!await ReadExactAsync(stream, peCoffHeader, ct))
        {
            return InvalidPeResult(fileSize, sha256);
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(peCoffHeader.AsSpan(0, 4)) != PeSignature)
        {
            return InvalidPeResult(fileSize, sha256);
        }

        var machine = BinaryPrimitives.ReadUInt16LittleEndian(peCoffHeader.AsSpan(4, 2));
        var characteristics = BinaryPrimitives.ReadUInt16LittleEndian(peCoffHeader.AsSpan(22, 2));

        return new PeInspectionResult(
            IsValidPe: true,
            Machine: machine,
            Is32BitX86: machine == MachineX86,
            IsLargeAddressAware: (characteristics & LargeAddressAwareFlag) != 0,
            Characteristics: characteristics,
            FileSize: fileSize,
            Sha256: sha256);
    }

    private static PeInspectionResult InvalidPeResult(long fileSize, string sha256) => new(
        IsValidPe: false,
        Machine: 0,
        Is32BitX86: false,
        IsLargeAddressAware: false,
        Characteristics: 0,
        FileSize: fileSize,
        Sha256: sha256);

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead), ct);
            if (read == 0)
            {
                return false;
            }
            totalRead += read;
        }
        return true;
    }

    /// <summary>
    /// Creates a copy of <paramref name="sourceExe"/> at <paramref name="destExe"/> with the
    /// IMAGE_FILE_LARGE_ADDRESS_AWARE (0x0020) COFF characteristic flag set.
    /// Never modifies <paramref name="sourceExe"/>.
    /// </summary>
    public static void CreateLargeAddressAwareCopy(string sourceExe, string destExe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceExe);
        ArgumentException.ThrowIfNullOrWhiteSpace(destExe);

        var fullSource = Path.GetFullPath(sourceExe);
        var fullDest = Path.GetFullPath(destExe);
        if (string.Equals(fullSource, fullDest, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Destination path must be different from source executable path.", nameof(destExe));
        }

        var bytes = File.ReadAllBytes(fullSource);
        if (!TryParsePeHeader(bytes, out var machine, out var characteristics, out var characteristicsOffset))
        {
            throw new InvalidDataException($"'{sourceExe}' is not a valid PE executable.");
        }

        if (machine != MachineX86)
        {
            throw new InvalidDataException($"'{sourceExe}' is not a 32-bit x86 PE executable (machine 0x{machine:X4}).");
        }

        var updated = (ushort)(characteristics | LargeAddressAwareFlag);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(characteristicsOffset, 2), updated);

        var destDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        File.WriteAllBytes(fullDest, bytes);
    }

    private static bool TryParsePeHeader(
        ReadOnlySpan<byte> bytes,
        out ushort machine,
        out ushort characteristics,
        out int characteristicsOffset)
    {
        machine = 0;
        characteristics = 0;
        characteristicsOffset = 0;

        if (bytes.Length < 0x40)
        {
            return false;
        }

        var dosMagic = BinaryPrimitives.ReadUInt16LittleEndian(bytes[..2]);
        if (dosMagic != DosSignature)
        {
            return false;
        }

        var eLfanew = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(ElfanewOffset, 4));
        if (eLfanew < 0 || eLfanew > bytes.Length - 24)
        {
            return false;
        }

        var peMagic = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(eLfanew, 4));
        if (peMagic != PeSignature)
        {
            return false;
        }

        // COFF File Header starts at e_lfanew + 4 (20 bytes)
        // Machine is at e_lfanew + 4 (2 bytes), Characteristics is at e_lfanew + 22 (2 bytes)
        machine = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(eLfanew + 4, 2));
        characteristicsOffset = eLfanew + 22;
        characteristics = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(characteristicsOffset, 2));
        return true;
    }
}
