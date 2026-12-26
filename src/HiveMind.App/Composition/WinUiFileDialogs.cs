using System.Runtime.InteropServices;
using HiveMind.Interop.Platform;
using HiveMind.ViewModels.Services;

namespace HiveMind.App.Composition;

/// <summary>The system's file dialogs, over one window.</summary>
/// <param name="owner">The window's handle.</param>
/// <param name="dispatcher">The UI thread, for the notice.</param>
/// <param name="notices">Where a dialog that failed is said.</param>
/// <param name="localize">Looks up a string by its key.</param>
internal sealed class WinUiFileDialogs(
    nint owner, IUiDispatcher dispatcher, INotificationService notices, Func<string, string> localize) : IFileDialogs
{
    /// <inheritdoc/>
    public Task<string?> PickSaveFileAsync(string suggestedName, IReadOnlyList<FileType> types) =>
        PickAsync(() => CommonFileDialog.PickSaveAsync(owner, suggestedName, Filters(types)));

    /// <inheritdoc/>
    public Task<string?> PickOpenFileAsync(IReadOnlyList<FileType> types) =>
        PickAsync(() => CommonFileDialog.PickOpenAsync(owner, Filters(types)));

    private static (string Label, string Extension)[] Filters(IReadOnlyList<FileType> types) =>
        [.. types.Select(type => (type.Label, type.Extension))];

    private async Task<string?> PickAsync(Func<Task<string?>> pick)
    {
        try
        {
            return await pick().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            var details = ex.Message;
            dispatcher.Post(() => notices.Show(new Notice(
                NoticeSeverity.Error, localize("FileDialog_Failed_Title"), localize("FileDialog_Failed_Message"), details)));
            return null;
        }
    }
}
