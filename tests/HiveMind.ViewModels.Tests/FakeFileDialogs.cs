using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// An <see cref="IFileDialogs"/> that answers every dialog with a path set in advance, or with
/// <see langword="null"/>, as when the user cancels.
/// </summary>
internal sealed class FakeFileDialogs : IFileDialogs
{
    /// <summary>What the save dialog answers.</summary>
    public string? SavePath { get; set; }

    /// <summary>What the open dialog answers.</summary>
    public string? OpenPath { get; set; }

    public Task<string?> PickSaveFileAsync(string suggestedName, IReadOnlyList<FileType> types) => Task.FromResult(SavePath);

    public Task<string?> PickOpenFileAsync(IReadOnlyList<FileType> types) => Task.FromResult(OpenPath);
}
