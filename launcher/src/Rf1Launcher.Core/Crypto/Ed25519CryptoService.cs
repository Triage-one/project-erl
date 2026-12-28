using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Rf1Launcher.Core.Crypto;

/// <summary>
/// Represents an Ed25519 key pair with its deterministic key identifier.
/// </summary>
/// <param name="PublicKey">The 32-byte Ed25519 public key.</param>
/// <param name="PrivateSeed">The 32-byte Ed25519 private seed.</param>
/// <param name="KeyId">The first 8 bytes of SHA-256(PublicKey) formatted as lowercase hexadecimal.</param>
public sealed record Ed25519KeyPair(byte[] PublicKey, byte[] PrivateSeed, string KeyId);

/// <summary>
/// Represents the serialized JSON format for an offline league admin Ed25519 key file.
/// </summary>
public sealed record AdminKeyFile(
    string KeyId,
    string Algorithm,
    DateTimeOffset CreatedUtc,
    string PublicKeyBase64,
    string PrivateKeyBase64)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Creates an <see cref="AdminKeyFile"/> from an <see cref="Ed25519KeyPair"/>.
    /// </summary>
    public static AdminKeyFile FromKeyPair(Ed25519KeyPair keyPair) => new(
        keyPair.KeyId,
        "Ed25519",
        DateTimeOffset.UtcNow,
        Convert.ToBase64String(keyPair.PublicKey),
        Convert.ToBase64String(keyPair.PrivateSeed));

    /// <summary>
    /// Saves the admin key file to disk as UTF-8 JSON.
    /// </summary>
    public async Task SaveAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(this, JsonOptions);
        await File.WriteAllTextAsync(path, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
    }

    /// <summary>
    /// Loads an <see cref="AdminKeyFile"/> from disk.
    /// </summary>
    public static async Task<AdminKeyFile> LoadAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = await File.ReadAllTextAsync(path, ct);
        return JsonSerializer.Deserialize<AdminKeyFile>(json, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize AdminKeyFile from '{path}'.");
    }
}

/// <summary>
/// Pure-managed RFC 8032 Ed25519 signing and verification service backed by BouncyCastle.
/// </summary>
public static class Ed25519CryptoService
{
    public const int PublicKeySize = 32;
    public const int PrivateSeedSize = 32;
    public const int SignatureSize = 64;

    /// <summary>
    /// Generates a new Ed25519 key pair using a cryptographically secure random number generator.
    /// </summary>
    public static Ed25519KeyPair GenerateKeyPair()
    {
        var random = new SecureRandom();
        var privateParams = new Ed25519PrivateKeyParameters(random);
        var publicParams = privateParams.GeneratePublicKey();

        var publicKey = publicParams.GetEncoded();
        var privateSeed = privateParams.GetEncoded();
        var keyId = ComputeKeyId(publicKey);

        return new Ed25519KeyPair(publicKey, privateSeed, keyId);
    }

    /// <summary>
    /// Derives the 32-byte Ed25519 public key from a 32-byte private seed.
    /// </summary>
    public static byte[] DerivePublicKey(ReadOnlySpan<byte> privateSeed32)
    {
        if (privateSeed32.Length != PrivateSeedSize)
        {
            throw new ArgumentException($"Private seed must be {PrivateSeedSize} bytes.", nameof(privateSeed32));
        }

        var privateParams = new Ed25519PrivateKeyParameters(privateSeed32.ToArray(), 0);
        return privateParams.GeneratePublicKey().GetEncoded();
    }

    /// <summary>
    /// Computes the KeyId (first 8 bytes of SHA-256 of the public key, lowercase hex).
    /// </summary>
    public static string ComputeKeyId(ReadOnlySpan<byte> publicKey)
    {
        if (publicKey.Length != PublicKeySize)
        {
            throw new ArgumentException($"Public key must be {PublicKeySize} bytes.", nameof(publicKey));
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(publicKey, hash);
        return Convert.ToHexString(hash[..8]).ToLowerInvariant();
    }

    /// <summary>
    /// Signs the exact message bytes with the given 32-byte Ed25519 private seed.
    /// </summary>
    public static byte[] Sign(ReadOnlySpan<byte> message, ReadOnlySpan<byte> privateSeed32)
    {
        if (privateSeed32.Length != PrivateSeedSize)
        {
            throw new ArgumentException($"Private seed must be {PrivateSeedSize} bytes.", nameof(privateSeed32));
        }

        var privateKey = new Ed25519PrivateKeyParameters(privateSeed32.ToArray(), 0);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, privateKey);
        signer.BlockUpdate(message.ToArray(), 0, message.Length);
        return signer.GenerateSignature();
    }

    /// <summary>
    /// Signs the exact message bytes and returns the Base64-encoded 64-byte signature.
    /// </summary>
    public static string SignToBase64(ReadOnlySpan<byte> message, ReadOnlySpan<byte> privateSeed32)
    {
        var signature = Sign(message, privateSeed32);
        return Convert.ToBase64String(signature);
    }

    /// <summary>
    /// Verifies a 64-byte Ed25519 signature over the exact message bytes using the 32-byte public key.
    /// Returns false cleanly on invalid key or signature lengths.
    /// </summary>
    public static bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature64, ReadOnlySpan<byte> publicKey32)
    {
        if (signature64.Length != SignatureSize || publicKey32.Length != PublicKeySize)
        {
            return false;
        }

        try
        {
            var publicKey = new Ed25519PublicKeyParameters(publicKey32.ToArray(), 0);
            var verifier = new Ed25519Signer();
            verifier.Init(forSigning: false, publicKey);
            verifier.BlockUpdate(message.ToArray(), 0, message.Length);
            return verifier.VerifySignature(signature64.ToArray());
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Verifies a Base64-encoded Ed25519 signature over the exact message bytes using the 32-byte public key.
    /// Returns false cleanly on malformed Base64 or invalid lengths.
    /// </summary>
    public static bool VerifyBase64(ReadOnlySpan<byte> message, string? signatureBase64, ReadOnlySpan<byte> publicKey32)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || publicKey32.Length != PublicKeySize)
        {
            return false;
        }

        byte[] signatureBytes;
        try
        {
            signatureBytes = Convert.FromBase64String(signatureBase64.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        return Verify(message, signatureBytes, publicKey32);
    }
}
