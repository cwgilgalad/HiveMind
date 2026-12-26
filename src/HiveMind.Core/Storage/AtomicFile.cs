using System.Text;

namespace HiveMind.Core.Storage;

/// <summary>
/// Replaces a file in one step, so a crash or a full disk leaves either the old file or the new one,
/// never half of each (R141).
/// </summary>
internal static class AtomicFile
{
    // UTF-8 without a byte order mark; a string that can't be encoded throws instead of writing '?'.
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Writes <paramref name="text"/> as UTF-8 without a BOM to <c>&lt;path&gt;.tmp</c>, flushes it
    /// to disk, then moves it over <paramref name="path"/>.
    /// </summary>
    /// <exception cref="IOException">The write or the move failed; <paramref name="path"/> is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied; <paramref name="path"/> is as it was.</exception>
    public static void WriteAllText(string path, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(text);

        var bytes = _utf8.GetBytes(text);
        var temp = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: the next write replaces a leftover .tmp anyway.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort, as above.
        }
    }
}
