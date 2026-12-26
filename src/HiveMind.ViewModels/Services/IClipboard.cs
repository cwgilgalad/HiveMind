namespace HiveMind.ViewModels.Services;

/// <summary>The system clipboard, for text only.</summary>
public interface IClipboard
{
    /// <summary>Reads the clipboard's text.</summary>
    /// <returns>The text, or null when the clipboard holds none.</returns>
    Task<string?> GetTextAsync();

    /// <summary>Puts text on the clipboard.</summary>
    /// <param name="text">The text to copy.</param>
    void SetText(string text);
}
