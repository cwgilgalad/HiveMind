using System.Buffers;
using HiveMind.Core.Registry;
using Windows.Win32;

namespace HiveMind.Interop.Registry;

/// <summary>
/// Resolves indirect strings such as <c>@%SystemRoot%\system32\shell32.dll,-21769</c> with
/// <c>SHLoadIndirectString</c>, but only from a resource file on a local fixed drive: a network share,
/// a relative path or an odd path form is refused before Windows loads anything (spec VIEW-03).
/// </summary>
public sealed class IndirectStringResolver : IIndirectStringResolver
{
    private const uint DriveFixed = 3;
    private const int FirstBufferLength = 1_024;
    private const int LargestBufferLength = 32_768;
    private static readonly SearchValues<char> _refusedPathChars = SearchValues.Create("/?*\"<>|");

    /// <inheritdoc/>
    public string? Resolve(string indirectString)
    {
        // R129: a string that cannot be resolved is shown raw, so no failure may escape from here.
        try
        {
            return ResolveChecked(indirectString);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static string? ResolveChecked(string indirectString)
    {
        if (string.IsNullOrEmpty(indirectString) || indirectString[0] != '@' || !OperatingSystem.IsWindows())
        {
            return null;
        }

        // A packaged app's resource, @{PackageFullName?ms-resource://...}, names no file to vet.
        if (indirectString.StartsWith("@{", StringComparison.Ordinal))
        {
            return Load(indirectString);
        }

        var question = indirectString.IndexOf('?', StringComparison.Ordinal);
        var end = question >= 0 ? question : indirectString.LastIndexOf(',');
        if (end <= 1)
        {
            return null;
        }

        var file = Environment.ExpandEnvironmentVariables(indirectString[1..end]);
        return IsAllowedResourcePath(file) ? Load("@" + file + indirectString[end..]) : null;
    }

    /// <summary>
    /// Whether a resource file may be loaded: a full path on a local fixed drive, such as
    /// <c>C:\Windows\System32\shell32.dll</c>, with no <c>..</c>, stream, device or forward-slash forms.
    /// </summary>
    /// <param name="path">The path, already expanded.</param>
    /// <returns>True when the path is safe to load from.</returns>
    public static bool IsAllowedResourcePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 4 || !char.IsAsciiLetter(path[0])
            || path[1] != ':' || path[2] != '\\')
        {
            return false;
        }

        if (path.IndexOf(':', 2) >= 0 || path.AsSpan().ContainsAny(_refusedPathChars) || path.Any(char.IsControl))
        {
            return false;
        }

        foreach (var segment in path[3..].Split('\\'))
        {
            if (segment.TrimEnd('.', ' ').Length == 0)
            {
                return false;
            }
        }

        return OperatingSystem.IsWindows() && PInvoke.GetDriveType(path[..3]) == DriveFixed;
    }

    private static string? Load(string source)
    {
        foreach (var length in (int[])[FirstBufferLength, LargestBufferLength])
        {
            var buffer = new char[length];
            if (PInvoke.SHLoadIndirectString(source, buffer).Failed)
            {
                continue;
            }

            var text = buffer.AsSpan();
            var nul = text.IndexOf('\0');
            if (nul >= 0 && nul < length - 1)
            {
                return new string(text[..nul]);
            }
        }

        return null;
    }
}
