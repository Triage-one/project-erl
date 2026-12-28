using System.Text;
using System.Text.Json;

namespace Rf1Launcher.Core.Networking;

/// <summary>
/// A saved favorite rFactor server entry.
/// </summary>
public sealed record FavoriteServer(
    string Name,
    string Host,
    int Port,
    string? CompanionUrl = null,
    bool UseCompanion = false);

/// <summary>
/// Persists favorite server entries as UTF-8 JSON.
/// </summary>
public sealed class FavoritesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task<IReadOnlyList<FavoriteServer>> LoadAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return Array.Empty<FavoriteServer>();
        }

        var json = await File.ReadAllTextAsync(path, ct);
        return JsonSerializer.Deserialize<List<FavoriteServer>>(json, JsonOptions) ?? [];
    }

    public async Task SaveAsync(string path, IEnumerable<FavoriteServer> servers, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(servers);

        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(servers.ToList(), JsonOptions);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), ct).ConfigureAwait(false);
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }
}
