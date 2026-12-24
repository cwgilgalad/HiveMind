namespace HiveMind.ViewModels.Services;

/// <summary>Shows notices: InfoBars that stay until dismissed, and toasts that go by themselves.</summary>
public interface INotificationService
{
    /// <summary>The InfoBar notices showing now, oldest first.</summary>
    IReadOnlyList<Notice> Active { get; }

    /// <summary>Shows a notice as an InfoBar, which stays until it is dismissed.</summary>
    /// <param name="notice">The notice to show.</param>
    void Show(Notice notice);

    /// <summary>Shows a notice as a toast, which goes after a few seconds.</summary>
    /// <param name="notice">The notice to show.</param>
    void Toast(Notice notice);

    /// <summary>Removes an InfoBar notice.</summary>
    /// <param name="notice">The notice to remove; one that isn't showing is ignored.</param>
    void Dismiss(Notice notice);
}
