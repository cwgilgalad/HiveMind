using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

/// <summary>An <see cref="IClipboard"/> that holds one string in memory, or nothing.</summary>
internal sealed class FakeClipboard : IClipboard
{
    private readonly Lock _gate = new();
    private string? _text;

    /// <summary>The text on the clipboard, or <see langword="null"/> when it holds none.</summary>
    public string? Text
    {
        get
        {
            lock (_gate)
            {
                return _text;
            }
        }

        set
        {
            lock (_gate)
            {
                _text = value;
            }
        }
    }

    public Task<string?> GetTextAsync() => Task.FromResult(Text);

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
    }
}
