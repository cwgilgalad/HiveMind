namespace HiveMind.ViewModels.Services;

/// <summary>A file type a file dialog offers.</summary>
/// <param name="Label">The text the dialog shows, already localized, such as <c>Registry file</c>.</param>
/// <param name="Extension">The extension with its dot, such as <c>.reg</c>.</param>
public sealed record FileType(string Label, string Extension);

/// <summary>The system's open and save file dialogs.</summary>
public interface IFileDialogs
{
    /// <summary>Asks the user where to save a file.</summary>
    /// <param name="suggestedName">The file name the dialog starts with, without a folder.</param>
    /// <param name="types">The file types to offer, the first being the default.</param>
    /// <returns>The full path the user picked, or null when they cancelled.</returns>
    Task<string?> PickSaveFileAsync(string suggestedName, IReadOnlyList<FileType> types);

    /// <summary>Asks the user for a file to open.</summary>
    /// <param name="types">The file types to offer, the first being the default.</param>
    /// <returns>The full path the user picked, or null when they cancelled.</returns>
    Task<string?> PickOpenFileAsync(IReadOnlyList<FileType> types);
}
