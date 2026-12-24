namespace HiveMind.ViewModels.Export;

/// <summary>
/// Writes a file under a temporary name and moves it into place once it is complete, so a write that
/// fails or is cancelled leaves whatever the user had there as it was.
/// </summary>
internal static class PartialFile
{
    /// <summary>
    /// Writes <c>&lt;path&gt;.partial</c>, flushes it to disk and moves it over <paramref name="path"/>.
    /// A leftover <c>.partial</c> file is replaced. Call it off the UI thread.
    /// </summary>
    /// <typeparam name="T">What <paramref name="write"/> returns.</typeparam>
    /// <param name="path">The file to write, replaced when it exists.</param>
    /// <param name="write">Writes the content. What it throws ends the call, after the cleanup.</param>
    /// <returns>What <paramref name="write"/> returned.</returns>
    /// <exception cref="IOException">The write or the move failed; <paramref name="path"/> is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied; <paramref name="path"/> is as it was.</exception>
    public static T Write<T>(string path, Func<Stream, T> write)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(write);

        // CreateNew never opens what is already there, so nothing is written through a link someone
        // left under the name. Both calls are outside the try: what they fail on isn't ours to delete.
        var partial = path + ".partial";
        File.Delete(partial);
        var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            T result;
            using (stream)
            {
                result = write(stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(partial, path, overwrite: true);
            return result;
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    private static void TryDelete(string partial)
    {
        try
        {
            File.Delete(partial);
        }
        catch (IOException)
        {
            // Best effort: the failure that led here is the one to report, and the next write to the
            // same path deletes the leftover first.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort, as above.
        }
    }
}
