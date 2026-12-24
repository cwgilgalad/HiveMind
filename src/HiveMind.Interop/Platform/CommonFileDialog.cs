using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;

namespace HiveMind.Interop.Platform;

/// <summary>
/// The system's save and open dialogs. <c>Windows.Storage.Pickers</c> fails in an elevated process, so
/// this uses the Win32 common item dialog. Each call runs its dialog on a new STA thread, so the
/// caller's thread is never inside a second message loop; the owner window is disabled while the
/// dialog is open. Every COM object is made, used and released on that thread.
/// </summary>
public static class CommonFileDialog
{
    private static readonly HRESULT _cancelled = PInvoke.HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_CANCELLED);

    /// <summary>Asks where to save a file. The dialog confirms before it returns a file that exists.</summary>
    /// <param name="owner">The window the dialog belongs to, or 0 for none.</param>
    /// <param name="suggestedName">The file name shown first.</param>
    /// <param name="types">
    /// The file types to choose from, the first of them selected: a label for the user, and an
    /// extension, which is a dot and letters or digits. A name typed without one gets the chosen type's.
    /// </param>
    /// <returns>
    /// The full path chosen, or <see langword="null"/> when the user cancelled. When the dialog fails,
    /// the task faults with what the runtime makes of its HRESULT: a <see cref="COMException"/>, or for
    /// a few codes another type, but never an <see cref="IOException"/>, which comes wrapped in an
    /// <see cref="InvalidOperationException"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="suggestedName"/> or <paramref name="types"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="types"/> is empty, or has an empty label or a bad extension.</exception>
    public static Task<string?> PickSaveAsync(
        nint owner, string suggestedName, IReadOnlyList<(string Label, string Extension)> types)
    {
        ArgumentNullException.ThrowIfNull(suggestedName);
        var filters = Filters(types);
        var defaultExtension = types[0].Extension[1..];
        return RunAsync(() => Pick(
            new FileSaveDialog(),
            owner,
            filters,
            FILEOPENDIALOGOPTIONS.FOS_OVERWRITEPROMPT | FILEOPENDIALOGOPTIONS.FOS_NOREADONLYRETURN,
            dialog =>
            {
                dialog.SetFileName(suggestedName);
                dialog.SetDefaultExtension(defaultExtension);
            }));
    }

    /// <summary>Asks for a file that exists, to open.</summary>
    /// <param name="owner">The window the dialog belongs to, or 0 for none.</param>
    /// <param name="types">The file types to choose from, as in <see cref="PickSaveAsync"/>.</param>
    /// <returns>As <see cref="PickSaveAsync"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="types"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="types"/> is empty, or has an empty label or a bad extension.</exception>
    public static Task<string?> PickOpenAsync(nint owner, IReadOnlyList<(string Label, string Extension)> types)
    {
        var filters = Filters(types);
        return RunAsync(() => Pick(
            new FileOpenDialog(), owner, filters, FILEOPENDIALOGOPTIONS.FOS_FILEMUSTEXIST, configure: null));
    }

    /// <summary>Checks the file types and turns each into the dialog's filter.</summary>
    /// <param name="types">The file types.</param>
    /// <returns>A name and a pattern, such as <c>*.reg</c>, for each type, in the same order.</returns>
    internal static (string Name, string Pattern)[] Filters(IReadOnlyList<(string Label, string Extension)> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (types.Count == 0)
        {
            throw new ArgumentException("A file dialog needs a file type.", nameof(types));
        }

        var filters = new (string Name, string Pattern)[types.Count];
        for (var i = 0; i < filters.Length; i++)
        {
            var (label, extension) = types[i];
            if (string.IsNullOrEmpty(label))
            {
                throw new ArgumentException("A file type needs a label.", nameof(types));
            }

            // A pattern is a list with wildcards, so anything else could show or save other types.
            if (extension is not ['.', _, ..] || !extension.Skip(1).All(char.IsAsciiLetterOrDigit))
            {
                throw new ArgumentException("An extension is a dot and letters or digits.", nameof(types));
            }

            filters[i] = (label, "*" + extension);
        }

        return filters;
    }

    // Runs a dialog on its own STA thread. Whatever happens there completes the task.
    private static Task<string?> RunAsync(Func<string?> pick)
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                result.SetResult(pick());
            }
            catch (IOException ex)
            {
                // The runtime makes some HRESULTs an IOException, which the caller would take for a
                // failure of the file or of the journal.
                result.SetException(new InvalidOperationException("The file dialog failed.", ex));
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "File dialog",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    // The dialog's thread. Shows the dialog and releases it.
    private static string? Pick(
        object comObject,
        nint owner,
        (string Name, string Pattern)[] filters,
        FILEOPENDIALOGOPTIONS options,
        Action<IFileDialog>? configure)
    {
        var strings = new List<nint>();
        try
        {
            var dialog = (IFileDialog)comObject;

            // NOCHANGEDIR: the process's current directory must not become a folder the user browsed to.
            dialog.GetOptions(out var defaults);
            dialog.SetOptions(defaults | options | FILEOPENDIALOGOPTIONS.FOS_FORCEFILESYSTEM
                | FILEOPENDIALOGOPTIONS.FOS_NOCHANGEDIR | FILEOPENDIALOGOPTIONS.FOS_PATHMUSTEXIST);
            SetFilters(dialog, filters, strings);
            configure?.Invoke(dialog);
            try
            {
                dialog.Show((HWND)owner);
            }
            catch (COMException ex) when (ex.HResult == _cancelled.Value)
            {
                return null;
            }

            dialog.GetResult(out var item);
            try
            {
                return FileSystemPath(item);
            }
            finally
            {
                _ = Marshal.FinalReleaseComObject(item);
            }
        }
        finally
        {
            _ = Marshal.FinalReleaseComObject(comObject);
            strings.ForEach(Marshal.FreeCoTaskMem);
        }
    }

    // Adds each string it allocates to the list. They stay until the dialog is gone, since nothing
    // documents that it copies them.
    private static unsafe void SetFilters(IFileDialog dialog, (string Name, string Pattern)[] filters, List<nint> strings)
    {
        var specs = new COMDLG_FILTERSPEC[filters.Length];
        for (var i = 0; i < specs.Length; i++)
        {
            specs[i].pszName = Copy(filters[i].Name);
            specs[i].pszSpec = Copy(filters[i].Pattern);
        }

        dialog.SetFileTypes(specs);

        // Counted from 1.
        dialog.SetFileTypeIndex(1);

        PCWSTR Copy(string text)
        {
            var copy = Marshal.StringToCoTaskMemUni(text);
            strings.Add(copy);
            return new PCWSTR((char*)copy);
        }
    }

    private static unsafe string FileSystemPath(IShellItem item)
    {
        item.GetDisplayName(SIGDN.SIGDN_FILESYSPATH, out var path);
        try
        {
            return path.ToString();
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)path.Value);
        }
    }
}
