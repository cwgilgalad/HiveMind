using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;

namespace HiveMind.TestKit;

/// <summary>
/// A throwaway registry hive in its own new folder, loaded as a process-private app hive with
/// <c>RegLoadAppKeyW</c>. It needs no admin rights and never touches the live registry. Disposing it
/// closes every handle it gave out, which unloads the hive, and then deletes the folder.
/// </summary>
public sealed class TempHive : IDisposable
{
    private const string HiveFileName = "hive.dat";

    private static readonly TimeSpan _deleteRetryWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _deleteRetryDelay = TimeSpan.FromMilliseconds(50);

    private readonly string _folder;
    private readonly Lock _gate = new();

    // Root plus the handle behind every OpenRoot key (decision R48). Disposing the hive closes them
    // all, so a key a caller forgot to dispose can't keep the hive loaded.
    private readonly List<SafeRegistryHandle> _handles = [];
    private bool _disposed;

    private TempHive(string folder, string hivePath, SafeRegistryHandle root)
    {
        _folder = folder;
        HivePath = hivePath;
        Root = root;
        _handles.Add(root);
    }

    /// <summary>The full path of the hive file. Windows keeps its <c>.LOG1</c> and <c>.LOG2</c> files beside it.</summary>
    public string HivePath { get; }

    /// <summary>The handle to the hive's root key, opened with <c>KEY_ALL_ACCESS</c>.</summary>
    public SafeRegistryHandle Root { get; }

    /// <summary>
    /// Creates a new folder under <paramref name="parentDirectory"/> and loads an empty hive from a
    /// file in it. Windows creates the hive file, because it doesn't exist yet.
    /// </summary>
    /// <param name="parentDirectory">The folder to create the hive folder in. The default is the user's temp folder.</param>
    /// <returns>The loaded hive.</returns>
    /// <exception cref="Win32Exception">Windows could not load the hive.</exception>
    public static TempHive Create(string? parentDirectory = null) => Load(writeHiveFile: null, parentDirectory);

    /// <summary>
    /// Creates a new folder under <paramref name="parentDirectory"/>, lets
    /// <paramref name="writeHiveFile"/> write a hive file there, and loads it. A test uses this for a
    /// hive whose keys need their own security descriptors, which a loaded app hive refuses to change
    /// (see <see cref="OfflineHive"/>).
    /// </summary>
    /// <param name="writeHiveFile">Writes the hive file at the full path it is given.</param>
    /// <param name="parentDirectory">
    /// The folder to create the hive folder in. The default is the user's temp folder.
    /// </param>
    /// <returns>The loaded hive.</returns>
    /// <exception cref="Win32Exception">Windows could not load the hive.</exception>
    public static TempHive CreateFrom(Action<string> writeHiveFile, string? parentDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(writeHiveFile);
        return Load(writeHiveFile, parentDirectory);
    }

    /// <summary>
    /// Opens a new, writable key over the hive's root. It holds its own handle to the root key, which
    /// <c>RegOpenKeyExW</c> opens with an empty subkey name (decision R47). Disposing the key closes
    /// that handle; disposing the hive closes it too, if the caller didn't.
    /// </summary>
    /// <returns>A writable key for the hive's root.</returns>
    /// <exception cref="ObjectDisposedException">The hive has been disposed.</exception>
    /// <exception cref="Win32Exception">Windows could not open the new handle.</exception>
    public RegistryKey OpenRoot()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var status = PInvoke.RegOpenKeyEx(Root, string.Empty, 0, REG_SAM_FLAGS.KEY_ALL_ACCESS, out var handle);
            if (status != WIN32_ERROR.ERROR_SUCCESS)
            {
                handle.Dispose();
                throw new Win32Exception((int)status, $"RegOpenKeyExW could not open the root of '{HivePath}' ({status}).");
            }

            _handles.Add(handle);
            return RegistryKey.FromHandle(handle);
        }
    }

    /// <summary>
    /// Closes every handle the hive gave out, which unloads it, and then deletes its folder, log files
    /// included. If Windows still holds the files, it retries for up to two seconds and then gives up
    /// without throwing.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var handle in _handles)
            {
                handle.Dispose();
            }

            _handles.Clear();
        }

        DeleteFolder();
    }

    private static TempHive Load(Action<string>? writeHiveFile, string? parentDirectory)
    {
        var parent = Path.GetFullPath(parentDirectory ?? Path.GetTempPath());
        var folder = Path.Combine(parent, $"HiveMind-Hive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var hivePath = Path.Combine(folder, HiveFileName);

        try
        {
            writeHiveFile?.Invoke(hivePath);
        }
        catch
        {
            Directory.Delete(folder, recursive: true);
            throw;
        }

        var status = PInvoke.RegLoadAppKey(
            ToExtendedLengthPath(hivePath),
            out var root,
            (uint)REG_SAM_FLAGS.KEY_ALL_ACCESS,
            PInvoke.REG_PROCESS_APPKEY);
        if (status != WIN32_ERROR.ERROR_SUCCESS)
        {
            root.Dispose();
            Directory.Delete(folder, recursive: true);
            throw new Win32Exception((int)status, $"RegLoadAppKeyW could not load '{hivePath}' ({status}).");
        }

        return new TempHive(folder, hivePath, root);
    }

    // RegLoadAppKeyW rejects a path of MAX_PATH or more unless it has the \\?\ prefix, and the spec
    // allows no MAX_PATH assumptions (section 7.3). Drive-letter paths get the prefix; others pass
    // through unchanged.
    private static string ToExtendedLengthPath(string fullPath) =>
        fullPath.Length > 2 && fullPath[1] == ':' ? $@"\\?\{fullPath}" : fullPath;

    private void DeleteFolder()
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                if (Directory.Exists(_folder))
                {
                    Directory.Delete(_folder, recursive: true);
                }

                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (Stopwatch.GetElapsedTime(start) >= _deleteRetryWindow)
                {
                    // The folder leaks. Dispose never throws, and the folder test catches the leak.
                    return;
                }

                Thread.Sleep(_deleteRetryDelay);
            }
        }
    }
}
