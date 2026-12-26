using System.Runtime.InteropServices;
using HiveMind.ViewModels.Services;
using Windows.ApplicationModel.DataTransfer;

namespace HiveMind.App.Composition;

/// <summary>The Windows clipboard. Call it on the UI thread.</summary>
/// <param name="notices">Where a copy that failed is said.</param>
/// <param name="localize">Looks up a string by its key.</param>
internal sealed class WinUiClipboard(INotificationService notices, Func<string, string> localize) : IClipboard
{
    /// <inheritdoc/>
    public async Task<string?> GetTextAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            return content.Contains(StandardDataFormats.Text) ? await content.GetTextAsync() : null;
        }
        catch (Exception ex) when (IsBusy(ex))
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void SetText(string text)
    {
        var content = new DataPackage();
        content.SetText(text);
        try
        {
            Clipboard.SetContent(content);

            // Without it the text goes when HiveMind closes.
            Clipboard.Flush();
        }
        catch (Exception ex) when (IsBusy(ex))
        {
            notices.Show(new Notice(
                NoticeSeverity.Warning, localize("Clipboard_Busy_Title"), localize("Clipboard_Busy_Message")));
        }
    }

    // Another program holds the clipboard, or HiveMind isn't in front.
    private static bool IsBusy(Exception ex) => ex is COMException or UnauthorizedAccessException;
}
