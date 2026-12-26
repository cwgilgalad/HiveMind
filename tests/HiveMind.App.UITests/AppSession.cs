using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace HiveMind.App.UITests;

/// <summary>
/// HiveMind running from the <see cref="PortableCopy"/>, driven through UI Automation. Every wait
/// polls for what it waits for, with a limit (R120). Dispose it to end the process.
/// </summary>
internal sealed class AppSession : IDisposable
{
    /// <summary>Names the folder that gets the pictures of the window. Without it none is made.</summary>
    public const string ScreenshotVariable = "HIVEMIND_SCREENSHOT_DIR";

    private const int MaxDumpedElements = 250;

    // WinUI's class for a window. Its popups have others.
    private const string WindowClass = "WinUIDesktopWin32WindowClass";

    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _poll = TimeSpan.FromMilliseconds(100);

    // What the processes wrote to their error output.
    private readonly ConcurrentQueue<string> _errors = [];
    private Process _process;

    private AppSession(string[] args)
    {
        Automation = new UIA3Automation();
        try
        {
            _process = Launch(args);
            Window = FindWindow();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The window the process opened first.</summary>
    public Window Window { get; private set; }

    public UIA3Automation Automation { get; }

    /// <summary>Whether the process is still there.</summary>
    public bool IsRunning => !_process.HasExited;

    /// <summary>The folder that gets the pictures of the window, or null.</summary>
    public static string? ScreenshotFolder =>
        Environment.GetEnvironmentVariable(ScreenshotVariable) is { Length: > 0 } folder ? folder : null;

    /// <summary>The names of the tabs, left to right.</summary>
    public IReadOnlyList<string> TabNames => [.. Tabs().Select(tab => tab.Name)];

    /// <summary>Starts HiveMind with no data from earlier starts, and waits for its window.</summary>
    /// <param name="args">The command line.</param>
    public static AppSession Start(params string[] args)
    {
        PortableCopy.DeleteData();
        var session = new AppSession(args);
        try
        {
            session.WaitUntil(() => PortableCopy.HasData, "HiveMind keeps its data in the portable copy");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Runs a step of a test. A program that dies during it, such as in a fail-fast (0xC000027B), is
    /// gone before FlaUI finds it or its window, and FlaUI then reports only a missing process id. This
    /// reports the program's exit code instead.
    /// </summary>
    public static T WhileRunning<T>(Process process, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (process.HasExited)
        {
            throw new InvalidOperationException($"HiveMind.exe exited with code 0x{process.ExitCode:X8} during the test.", ex);
        }
    }

    /// <summary>Starts HiveMind once more beside this one, on the same data.</summary>
    public static AppSession StartAnother() => new([]);

    /// <summary>Closes the window, waits for the process to end, and starts again with the data kept.</summary>
    /// <param name="args">The command line.</param>
    public void Restart(params string[] args)
    {
        Window.Close();
        WaitForCleanExit();
        _process.Dispose();
        _process = Launch(args);
        Window = FindWindow();
    }

    /// <summary>Waits for the process to end, and checks that it ended with exit code 0.</summary>
    public void WaitForCleanExit()
    {
        if (!_process.WaitForExit(_limit))
        {
            Assert.Fail($"HiveMind.exe was still running {_limit.TotalSeconds} s after its last window closed. On screen:{Environment.NewLine}{Dump()}");
        }

        Assert.True(_process.ExitCode == 0, Exit());
    }

    /// <summary>The windows of the process that show now.</summary>
    public IReadOnlyList<Window> Windows() =>
        [.. TopLevel().Where(element => element.ClassName == WindowClass).Select(element => element.AsWindow())];

    /// <summary>Waits for an element in any window or menu of the process.</summary>
    public AutomationElement Find(string what, Func<ConditionFactory, ConditionBase> condition) =>
        WaitFor(() => FindAll(condition) is [var first, ..] ? first : null, what);

    /// <summary>Waits for the element with an AutomationId.</summary>
    public AutomationElement FindById(string automationId) =>
        Find($"the element '{automationId}'", cf => cf.ByAutomationId(automationId));

    /// <summary>Waits for a menu item with a name, in the menu bar or in a menu that is open.</summary>
    public AutomationElement FindMenuItem(string name) =>
        Find($"the menu item '{name}'", cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName(name)));

    /// <summary>Every element that matches now, in every window and menu of the process.</summary>
    public IReadOnlyList<AutomationElement> FindAll(Func<ConditionFactory, ConditionBase> condition) =>
        [.. TopLevel().SelectMany(element => element.FindAllDescendants(condition))];

    /// <summary>The tabs of the first window, left to right.</summary>
    public IReadOnlyList<AutomationElement> Tabs() =>
        Window.FindFirstDescendant(cf => cf.ByAutomationId("TabStrip")) is { } strip
            ? strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
            : [];

    /// <summary>Opens a menu, then a submenu of it when one is named.</summary>
    public void OpenMenu(string menu, string? submenu = null)
    {
        Expand(menu);
        if (submenu is not null)
        {
            Expand(submenu);
        }
    }

    /// <summary>Opens the menu of a menu item that shows now.</summary>
    public void Expand(string name) => FindMenuItem(name).Patterns.ExpandCollapse.Pattern.Expand();

    /// <summary>Closes the menu of a menu item.</summary>
    public void Collapse(string name) => FindMenuItem(name).Patterns.ExpandCollapse.Pattern.Collapse();

    /// <summary>Clicks a menu item, as assistive technology does.</summary>
    public void Choose(string name)
    {
        var item = FindMenuItem(name);
        if (item.Patterns.Invoke.TryGetPattern(out var invoke))
        {
            invoke.Invoke();
        }
        else if (item.Patterns.Toggle.TryGetPattern(out var toggle))
        {
            toggle.Toggle();
        }
        else
        {
            item.Patterns.SelectionItem.Pattern.Select();
        }
    }

    /// <summary>Presses keys together in the first window.</summary>
    public void Press(params VirtualKeyShort[] keys)
    {
        WaitUntil(
            () =>
            {
                Window.SetForeground();
                Window.Focus();
                return Automation.FocusedElement() is { } focused && focused.Properties.ProcessId.ValueOrDefault == _process.Id;
            },
            "HiveMind has the keyboard");
        Keyboard.TypeSimultaneously(keys);
    }

    /// <summary>Gives an element of the first window the keyboard.</summary>
    public void FocusOn(AutomationElement element) =>
        WaitUntil(
            () =>
            {
                Window.SetForeground();
                element.Focus();
                return element.Properties.HasKeyboardFocus.ValueOrDefault;
            },
            $"'{element.Properties.AutomationId.ValueOrDefault}' has the keyboard");

    /// <summary>
    /// Saves a picture of the first window as a PNG in <see cref="ScreenshotFolder"/>, or of the whole
    /// screen before there is a window. Does nothing when no folder is set.
    /// </summary>
    /// <param name="name">The file's name, without the extension.</param>
    /// <returns>The file, or null when no folder is set.</returns>
    public string? Save(string name)
    {
        if (ScreenshotFolder is not { } folder)
        {
            return null;
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, string.Join('_', name.Split(Path.GetInvalidFileNameChars())) + ".png");
        using var image = Capture.Element(Window ?? Automation.GetDesktop());
        image.Bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    /// <summary>Waits until something is so.</summary>
    /// <param name="condition">Asked again and again.</param>
    /// <param name="what">What the test waits for, for the failure's text.</param>
    public void WaitUntil(Func<bool> condition, string what) => WaitFor(() => condition() ? this : null, what);

    /// <summary>Waits until a probe returns something.</summary>
    /// <param name="probe">Asked again and again. An element that goes away meanwhile counts as nothing yet.</param>
    /// <param name="what">What the test waits for, for the failure's text.</param>
    public T WaitFor<T>(Func<T?> probe, string what)
        where T : class
    {
        var found = Retry.WhileNull(
            () => _process.HasExited
                ? throw new InvalidOperationException($"While the test waited: {what}. {Exit()}")
                : Probe(probe),
            _limit,
            _poll).Result;
        if (found is null)
        {
            Probe(() => Save($"failed-{TestContext.Current.Test?.TestDisplayName}"));
            Assert.Fail($"Not so within {_limit.TotalSeconds} s: {what}. On screen:{Environment.NewLine}{Dump()}");
        }

        return found;
    }

    /// <summary>Ends the process if it still runs.</summary>
    public void Dispose()
    {
        if (_process is { } process)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }

            process.Dispose();
        }

        Automation.Dispose();
    }

    private static T? Probe<T>(Func<T?> probe)
        where T : class
    {
        try
        {
            return probe();
        }
        catch (Exception ex) when (ex is COMException or TimeoutException or FlaUI.Core.Exceptions.FlaUIException)
        {
            return null;
        }
    }

    private Process Launch(string[] args)
    {
        var process = Process.Start(new ProcessStartInfo(Path.Combine(PortableCopy.Folder, "HiveMind.exe"), args)
        {
            RedirectStandardError = true,
            WorkingDirectory = PortableCopy.Folder,
        }) ?? throw new InvalidOperationException("HiveMind.exe did not start.");
        process.ErrorDataReceived += (_, e) => _errors.Enqueue(e.Data ?? string.Empty);
        process.BeginErrorReadLine();
        return process;
    }

    // How the process ended, with what the .NET runtime wrote as it ended a process that failed.
    private string Exit()
    {
        // Until the last of the text is here, which the exit doesn't wait for.
        _process.WaitForExit();
        return $"HiveMind.exe exited with code 0x{_process.ExitCode:X8}. It wrote:{Environment.NewLine}{string.Join(Environment.NewLine, _errors)}";
    }

    private Window FindWindow() => WaitFor(() => Windows() is [var first, ..] ? first : null, "HiveMind shows a window");

    private AutomationElement[] TopLevel() =>
        Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_process.Id));

    // What a failed wait saw. CI is the only place these tests run, and its log is all there is.
    private string Dump()
    {
        var text = new StringBuilder();
        try
        {
            foreach (var element in TopLevel().SelectMany(top => top.FindAllDescendants().Prepend(top)).Take(MaxDumpedElements))
            {
                text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,
                    $"  {element.Properties.ControlType.ValueOrDefault} '{element.Properties.Name.ValueOrDefault}' #{element.Properties.AutomationId.ValueOrDefault}");
            }
        }
        catch (Exception ex) when (ex is COMException or TimeoutException or FlaUI.Core.Exceptions.FlaUIException)
        {
            text.AppendLine("  (the window changed while it was listed)");
        }

        return text.ToString();
    }
}
