namespace HiveMind.ViewModels.Services;

/// <summary>How serious a notice is, which picks its colour and icon.</summary>
public enum NoticeSeverity
{
    /// <summary>Something worth knowing.</summary>
    Info,

    /// <summary>Something finished as asked.</summary>
    Success,

    /// <summary>Something finished, but not wholly as asked.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>
/// A message for the user: an InfoBar in the window, or a toast. Every string is already localized.
/// </summary>
/// <param name="Severity">How serious it is.</param>
/// <param name="Title">The short headline.</param>
/// <param name="Message">What happened, and what the user can do about it.</param>
/// <param name="Details">
/// The technical details that Copy details puts on the clipboard. Every error has them, so the
/// constructor throws <see cref="ArgumentException"/> for an <see cref="NoticeSeverity.Error"/>
/// without details.
/// </param>
/// <param name="ActionLabel">The label of the notice's button, or null for no button.</param>
/// <param name="Action">What the button does, or null for no button.</param>
public sealed record Notice(
    NoticeSeverity Severity,
    string Title,
    string Message,
    string? Details = null,
    string? ActionLabel = null,
    Action? Action = null)
{
    /// <summary>The technical details, or null; never null for an error.</summary>
    public string? Details { get; init; } = Severity == NoticeSeverity.Error && string.IsNullOrWhiteSpace(Details)
        ? throw new ArgumentException("An error notice needs details, for Copy details.", nameof(Details))
        : Details;
}
