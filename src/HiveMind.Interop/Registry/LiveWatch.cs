using HiveMind.Core.Registry;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;

namespace HiveMind.Interop.Registry;

/// <summary>
/// Watches one key with <c>RegNotifyChangeKeyValue</c>: an event, a thread-pool wait, and a re-arm after
/// each signal. <c>REG_NOTIFY_THREAD_AGNOSTIC</c> lets any pool thread arm it, so the watch survives the
/// thread that armed it ending. Disposing it from inside the callback is safe.
/// </summary>
internal sealed class LiveWatch : IDisposable
{
    private const REG_NOTIFY_FILTER Filter =
        REG_NOTIFY_FILTER.REG_NOTIFY_CHANGE_NAME
        | REG_NOTIFY_FILTER.REG_NOTIFY_CHANGE_ATTRIBUTES
        | REG_NOTIFY_FILTER.REG_NOTIFY_CHANGE_LAST_SET
        | REG_NOTIFY_FILTER.REG_NOTIFY_CHANGE_SECURITY
        | REG_NOTIFY_FILTER.REG_NOTIFY_THREAD_AGNOSTIC;

    private readonly SafeRegistryHandle _key;
    private readonly AutoResetEvent _signal;
    private readonly Action _changed;
    private readonly Lock _gate = new();
    private RegisteredWaitHandle? _wait;
    private bool _armed;
    private bool _disposed;

    private LiveWatch(SafeRegistryHandle key, AutoResetEvent signal, Action changed)
    {
        _key = key;
        _signal = signal;
        _changed = changed;
    }

    /// <summary>Arms a watch on an open key. The watch owns the key from here on.</summary>
    /// <exception cref="RegistrySourceException">Windows refused the notification.</exception>
    internal static LiveWatch Start(RegistryPath path, SafeRegistryHandle key, Action changed)
    {
        var signal = new AutoResetEvent(false);
        var error = Arm(key, signal);
        if (error != WIN32_ERROR.NO_ERROR)
        {
            signal.Dispose();
            throw LiveSource.Failure(path, (int)error, "RegNotifyChangeKeyValue could not watch the key");
        }

        var watch = new LiveWatch(key, signal, changed) { _armed = true };
        var wait = ThreadPool.RegisterWaitForSingleObject(
            signal,
            static (state, _) => ((LiveWatch)state!).OnSignal(),
            watch,
            Timeout.Infinite,
            executeOnlyOnce: false);
        lock (watch._gate)
        {
            if (!watch._disposed)
            {
                watch._wait = wait;
                return watch;
            }
        }

        // The first callback already disposed the watch.
        wait.Unregister(null);
        return watch;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        RegisteredWaitHandle? wait;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            wait = _wait;
        }

        // Unregister without waiting, so a Dispose from inside the callback cannot deadlock.
        wait?.Unregister(null);
        _key.Dispose();
        _signal.Dispose();
    }

    private static WIN32_ERROR Arm(SafeRegistryHandle key, AutoResetEvent signal) =>
        PInvoke.RegNotifyChangeKeyValue(key, false, Filter, signal.SafeWaitHandle, true);

    private void OnSignal()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            // Re-arm before reporting, so a change made while the callback runs is not missed.
            if (_armed && Arm(_key, _signal) != WIN32_ERROR.NO_ERROR)
            {
                _armed = false;
            }
        }

        _changed();
    }
}
