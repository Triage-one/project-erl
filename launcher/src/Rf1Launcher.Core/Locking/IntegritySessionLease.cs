namespace Rf1Launcher.Core.Locking;

/// <summary>
/// Holds open read-only <see cref="FileStream"/> handles (<see cref="FileShare.Read"/>) acquired during
/// the single-pass integrity check, preventing write/delete TOCTOU swaps while rFactor.exe is running.
/// </summary>
public sealed class IntegritySessionLease : IDisposable
{
    private readonly List<FileStream> _lockedStreams;
    private readonly List<string> _lockedPaths;
    private bool _disposed;

    public IntegritySessionLease(IEnumerable<(string RelativePath, FileStream Stream)> lockedFiles)
    {
        ArgumentNullException.ThrowIfNull(lockedFiles);
        _lockedStreams = new List<FileStream>();
        _lockedPaths = new List<string>();

        foreach (var (relPath, stream) in lockedFiles)
        {
            _lockedPaths.Add(relPath);
            _lockedStreams.Add(stream);
        }
    }

    /// <summary>
    /// True while the lease has not been disposed.
    /// </summary>
    public bool IsActive => !_disposed;

    /// <summary>
    /// Number of files currently held locked by this lease.
    /// </summary>
    public int LockedFileCount => _disposed ? 0 : _lockedStreams.Count;

    /// <summary>
    /// Relative paths of all files held locked by this lease.
    /// </summary>
    public IReadOnlyList<string> LockedRelativePaths => _lockedPaths;

    /// <summary>
    /// Releases all open file lock handles.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var stream in _lockedStreams)
        {
            try
            {
                stream.Dispose();
            }
            catch
            {
                // Best-effort cleanup of remaining handles.
            }
        }
        _lockedStreams.Clear();
    }
}
