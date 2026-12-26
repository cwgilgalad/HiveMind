using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;

namespace HiveMind.App.Views;

/// <summary>What the keyboard holds down.</summary>
internal static class Keys
{
    /// <summary>
    /// Whether Ctrl, Alt or Shift is down. A key pressed with one of them is a shortcut, or nothing, but
    /// never the plain key.
    /// </summary>
    public static bool AnyModifier() => IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu) || IsDown(VirtualKey.Shift);

    /// <summary>Whether a key is down.</summary>
    /// <param name="key">The key.</param>
    public static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
