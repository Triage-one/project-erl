using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Pe;
using Rf1Launcher.Core.Vault;

namespace Rf1Launcher.AdminCli;

public static class Program
{
    private static readonly JsonSerializerOptions JsonOutputOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || IsHelpFlag(args[0]))
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        var command = args[0].ToLowerInvariant();
        var commandArgs = args[1..];

        if (commandArgs.Any(IsHelpFlag))
        {
            PrintCommandUsage(command);
            return 0;
        }

        try
        {
            return command switch
            {
                "keygen" => await RunKeygenAsync(commandArgs),
                "build-manifest" => await RunBuildManifestAsync(commandArgs),
                "verify" => await RunVerifyAsync(commandArgs),
                "inspect-exe" => await RunInspectExeAsync(commandArgs),
                _ => FailUsage($"Unknown command '{args[0]}'.")
            };
        }
        catch (CliUsageException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or FormatException or JsonException or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunKeygenAsync(string[] args)
    {
        var parsed = ParseArguments(
            args,
            valueFlags: ["--out", "--pub-out"],
            booleanFlags: []);

        var outPath = parsed.RequireValue("--out");
        var pubOutPath = parsed.GetOptionalValue("--pub-out");

        var keyPair = Ed25519CryptoService.GenerateKeyPair();
        var keyFile = AdminKeyFile.FromKeyPair(keyPair);
        await keyFile.SaveAsync(outPath);

        if (!string.IsNullOrWhiteSpace(pubOutPath))
        {
            var fullPubPath = Path.GetFullPath(pubOutPath);
            var pubDir = Path.GetDirectoryName(fullPubPath);
            if (!string.IsNullOrEmpty(pubDir))
            {
                Directory.CreateDirectory(pubDir);
            }

            await File.WriteAllTextAsync(fullPubPath, keyFile.PublicKeyBase64 + Environment.NewLine, new UTF8Encoding(false));
        }

        Console.WriteLine($"KeyId:      {keyPair.KeyId}");
        Console.WriteLine($"PublicKey:  {keyFile.PublicKeyBase64}");
        Console.WriteLine($"PrivateKey: {Path.GetFullPath(outPath)}");
        if (!string.IsNullOrWhiteSpace(pubOutPath))
        {
            Console.WriteLine($"PublicFile: {Path.GetFullPath(pubOutPath)}");
        }

        return 0;
    }

    private static async Task<int> RunBuildManifestAsync(string[] args)
    {
        var parsed = ParseArguments(
            args,
            valueFlags: ["--game-dir", "--key", "--league", "--mod", "--version", "--enroll-vault", "--out", "--sig-out"],
            booleanFlags: ["--allow-laa", "--no-mas"]);

        var gameDir = parsed.RequireValue("--game-dir");
        var keyPath = parsed.RequireValue("--key");
        var league = parsed.GetOptionalValue("--league");
        var mod = parsed.GetOptionalValue("--mod");
        var version = parsed.GetOptionalValue("--version");
        var vaultDir = parsed.GetOptionalValue("--enroll-vault");
        var outManifest = parsed.GetOptionalValue("--out");
        var outSig = parsed.GetOptionalValue("--sig-out");
        var allowLaa = parsed.HasFlag("--allow-laa");
        var includeMas = !parsed.HasFlag("--no-mas");

        if (!Directory.Exists(gameDir))
        {
            throw new DirectoryNotFoundException($"Game directory not found: '{Path.GetFullPath(gameDir)}'.");
        }

        var keyFile = await AdminKeyFile.LoadAsync(keyPath);
        var privateSeed = DecodeKeyBytes(keyFile.PrivateKeyBase64, Ed25519CryptoService.PrivateSeedSize, "private key");
        var publicKey = DecodeKeyBytes(keyFile.PublicKeyBase64, Ed25519CryptoService.PublicKeySize, "public key");
        var derivedPublicKey = Ed25519CryptoService.DerivePublicKey(privateSeed);
        if (!CryptographicOperations.FixedTimeEquals(publicKey, derivedPublicKey))
        {
            throw new InvalidDataException("Key file PublicKeyBase64 does not match the public key derived from PrivateKeyBase64.");
        }

        if (!string.IsNullOrWhiteSpace(vaultDir))
        {
            var vaultService = new ProtectedVaultService();
            var metadata = await vaultService.InitializeBaselineAsync(gameDir, vaultDir, overwrite: true);
            Console.WriteLine($"Vault enrolled: {Path.GetFullPath(vaultDir)} ({metadata.Binaries.Count} binaries)");
        }

        var baseModId = !string.IsNullOrWhiteSpace(mod)
            ? mod.Trim()
            : !string.IsNullOrWhiteSpace(league)
                ? league.Trim()
                : "F1_Challenge_1999_2002_v2";

        var effectiveModId = string.IsNullOrWhiteSpace(version)
            ? baseModId
            : $"{baseModId}-{version.Trim()}";

        var options = new ManifestBuildOptions(
            GameDir: gameDir,
            ModId: effectiveModId,
            OutputManifestPath: outManifest,
            OutputSignaturePath: outSig,
            AllowLargeAddressAware: allowLaa,
            IncludeVehicleMas: includeMas);

        var builder = new ManifestBuilder();
        var result = await builder.BuildAndSignAsync(options, privateSeed, publicKey);

        if (!string.IsNullOrWhiteSpace(league))
        {
            Console.WriteLine($"League:         {league}");
        }

        Console.WriteLine($"ModId:          {result.Manifest.ModId}");
        Console.WriteLine($"SignerKeyId:    {result.Manifest.SignerKeyId}");
        Console.WriteLine($"Entries:        {result.Manifest.Entries.Count}");
        Console.WriteLine($"ManifestPath:   {result.ManifestPath}");
        Console.WriteLine($"SignaturePath:  {result.SignaturePath}");
        Console.WriteLine($"ManifestSha256: {result.ManifestSha256}");

        return 0;
    }

    private static async Task<int> RunVerifyAsync(string[] args)
    {
        var parsed = ParseArguments(
            args,
            valueFlags: ["--game-dir", "--pub", "--vault-dir"],
            booleanFlags: ["--json"]);

        var gameDir = parsed.RequireValue("--game-dir");
        var pubArg = parsed.GetOptionalValue("--pub");
        var vaultDir = parsed.GetOptionalValue("--vault-dir");
        var jsonOutput = parsed.HasFlag("--json");

        if (!Directory.Exists(gameDir))
        {
            throw new DirectoryNotFoundException($"Game directory not found: '{Path.GetFullPath(gameDir)}'.");
        }

        var publicKeyBytes = await ResolvePublicKeyAsync(pubArg);

        var gate = new IntegrityGateService();
        var result = await gate.VerifyAndAcquireSessionLeaseAsync(
            gameDir,
            publicKeyBytes,
            vaultDir,
            acquireLocks: false);

        using var lease = result.Lease;

        if (jsonOutput)
        {
            var payload = new
            {
                result.BadgeState,
                result.Passed,
                result.ManifestSha256,
                result.PeLargeAddressAware,
                result.VerifiedFileCount,
                Violations = result.Violations.Select(v => new
                {
                    v.Kind,
                    v.RelativePath,
                    v.Message
                })
            };

            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOutputOptions));
        }
        else
        {
            Console.WriteLine($"Status:          {result.BadgeState}");
            Console.WriteLine($"Passed:          {result.Passed}");
            Console.WriteLine($"VerifiedFiles:   {result.VerifiedFileCount}");
            Console.WriteLine($"LargeAddress:    {result.PeLargeAddressAware}");
            if (!string.IsNullOrWhiteSpace(result.ManifestSha256))
            {
                Console.WriteLine($"ManifestSha256:  {result.ManifestSha256}");
            }

            if (result.Violations.Count > 0)
            {
                Console.WriteLine($"Violations ({result.Violations.Count}):");
                foreach (var violation in result.Violations)
                {
                    Console.WriteLine($"  - [{violation.Kind}] {violation.RelativePath}: {violation.Message}");
                }
            }
        }

        return result.BadgeState is VerificationBadgeState.Verified or VerificationBadgeState.Locked ? 0 : 2;
    }

    private static async Task<int> RunInspectExeAsync(string[] args)
    {
        var parsed = ParseArguments(
            args,
            valueFlags: ["--exe", "--make-laa-copy"],
            booleanFlags: []);

        var exePath = parsed.RequireValue("--exe");
        var destPath = parsed.GetOptionalValue("--make-laa-copy");

        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException($"Executable not found: '{Path.GetFullPath(exePath)}'.", exePath);
        }

        var info = await PeHeaderInspector.InspectFileAsync(exePath);
        PrintPeInfo("Source", Path.GetFullPath(exePath), info);

        if (!string.IsNullOrWhiteSpace(destPath))
        {
            PeHeaderInspector.CreateLargeAddressAwareCopy(exePath, destPath);
            var copyInfo = await PeHeaderInspector.InspectFileAsync(destPath);
            Console.WriteLine();
            PrintPeInfo("LAA Copy", Path.GetFullPath(destPath), copyInfo);
        }

        return info.IsValidPe ? 0 : 1;
    }

    private static void PrintPeInfo(string label, string fullPath, PeInspectionResult info)
    {
        Console.WriteLine($"{label}:               {fullPath}");
        Console.WriteLine($"IsValidPe:           {info.IsValidPe}");
        Console.WriteLine($"Machine:             0x{info.Machine:X4}");
        Console.WriteLine($"Is32BitX86:          {info.Is32BitX86}");
        Console.WriteLine($"IsLargeAddressAware: {info.IsLargeAddressAware}");
        Console.WriteLine($"Characteristics:     0x{info.Characteristics:X4}");
        Console.WriteLine($"FileSize:            {info.FileSize}");
        Console.WriteLine($"Sha256:              {info.Sha256}");
    }

    private static async Task<byte[]> ResolvePublicKeyAsync(string? pubArg)
    {
        if (string.IsNullOrWhiteSpace(pubArg))
        {
            return LauncherTrustStore.GetPinnedPublicKeyBytes();
        }

        string base64;
        if (File.Exists(pubArg))
        {
            var text = (await File.ReadAllTextAsync(pubArg)).Trim();
            if (text.StartsWith('{'))
            {
                var keyFile = JsonSerializer.Deserialize<AdminKeyFile>(text, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                }) ?? throw new InvalidDataException($"Failed to parse AdminKeyFile from '{pubArg}'.");
                base64 = keyFile.PublicKeyBase64;
            }
            else
            {
                base64 = text;
            }
        }
        else
        {
            base64 = pubArg.Trim();
        }

        return DecodeKeyBytes(base64, Ed25519CryptoService.PublicKeySize, "public key");
    }

    private static byte[] DecodeKeyBytes(string? base64, int expectedLength, string label)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            throw new InvalidDataException($"Missing or empty Base64 {label}.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64.Trim());
        }
        catch (FormatException ex)
        {
            throw new FormatException($"Invalid Base64 {label}: {ex.Message}", ex);
        }

        if (bytes.Length != expectedLength)
        {
            throw new InvalidDataException($"Expected {expectedLength}-byte Ed25519 {label}, got {bytes.Length} bytes.");
        }

        return bytes;
    }

    private static ParsedArgs ParseArguments(
        string[] args,
        IReadOnlyCollection<string> valueFlags,
        IReadOnlyCollection<string> booleanFlags)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var valueFlagSet = new HashSet<string>(valueFlags, StringComparer.OrdinalIgnoreCase);
        var boolFlagSet = new HashSet<string>(booleanFlags, StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (boolFlagSet.Contains(token))
            {
                flags.Add(token);
                continue;
            }

            if (valueFlagSet.Contains(token))
            {
                if (i + 1 >= args.Length)
                {
                    throw new CliUsageException($"Option '{token}' requires a value.");
                }

                var val = args[++i];
                if (string.IsNullOrWhiteSpace(val))
                {
                    throw new CliUsageException($"Option '{token}' cannot be empty.");
                }

                values[token] = val;
                continue;
            }

            throw new CliUsageException($"Unknown or unexpected argument '{token}'.");
        }

        return new ParsedArgs(values, flags);
    }

    private static bool IsHelpFlag(string arg) =>
        string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase)
        || string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase)
        || string.Equals(arg, "/?", StringComparison.OrdinalIgnoreCase);

    private static int FailUsage(string message)
    {
        Console.Error.WriteLine($"Error: {message}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Rf1Launcher.AdminCli - League integrity administration tool");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  keygen         --out <privateKeyJsonPath> [--pub-out <publicKeyTxtPath>]");
        Console.WriteLine("  build-manifest --game-dir <path> --key <privateKeyJsonPath> [--league <name>] [--mod <id>] [--version <ver>] [--enroll-vault <vaultDir>] [--out <manifestPath>] [--sig-out <sigPath>] [--allow-laa] [--no-mas]");
        Console.WriteLine("  verify         --game-dir <path> [--pub <base64OrPath>] [--vault-dir <vaultDir>] [--json]");
        Console.WriteLine("  inspect-exe    --exe <path> [--make-laa-copy <destPath>]");
    }

    private static void PrintCommandUsage(string command)
    {
        switch (command)
        {
            case "keygen":
                Console.WriteLine("Usage: keygen --out <privateKeyJsonPath> [--pub-out <publicKeyTxtPath>]");
                break;
            case "build-manifest":
                Console.WriteLine("Usage: build-manifest --game-dir <path> --key <privateKeyJsonPath> [--league <name>] [--mod <id>] [--version <ver>] [--enroll-vault <vaultDir>] [--out <manifestPath>] [--sig-out <sigPath>] [--allow-laa] [--no-mas]");
                break;
            case "verify":
                Console.WriteLine("Usage: verify --game-dir <path> [--pub <base64OrPath>] [--vault-dir <vaultDir>] [--json]");
                break;
            case "inspect-exe":
                Console.WriteLine("Usage: inspect-exe --exe <path> [--make-laa-copy <destPath>]");
                break;
            default:
                PrintUsage();
                break;
        }
    }

    private sealed class ParsedArgs(
        Dictionary<string, string> values,
        HashSet<string> flags)
    {
        public string RequireValue(string flag)
        {
            if (!values.TryGetValue(flag, out var value) || string.IsNullOrWhiteSpace(value))
            {
                throw new CliUsageException($"Missing required option '{flag}'.");
            }

            return value;
        }

        public string? GetOptionalValue(string flag) =>
            values.TryGetValue(flag, out var value) ? value : null;

        public bool HasFlag(string flag) => flags.Contains(flag);
    }

    private sealed class CliUsageException(string message) : Exception(message);
}
