using I18n = Duet.I18n;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace BackgroundAutomation;

internal static class BackgroundMouse
{
    internal readonly record struct Point(int X, int Y);
    internal readonly record struct Target(IntPtr Window, uint ProcessId);
    internal readonly record struct Message(uint Id, int WParam, Point Position);

    const uint MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202, RightDown = 0x0204, RightUp = 0x0205;
    const uint MouseWheel = 0x020A, MouseHorizontalWheel = 0x020E;
    const uint SideDown = 0x020B, SideUp = 0x020C;
    const int LeftButton = 1, RightButton = 2;

    public static object Windows(string processName)
    {
        if (processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) processName = processName[..^4];
        if (processName.Length is 0 or > 128 || processName.Contains('/') || processName.Contains('\\'))
            throw new ArgumentException("Supply an executable name such as mspaint.");
        var processIds = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process) processIds.Add((uint)process.Id);
        }
        var windows = new List<object>();
        EnumWindows((window, _) =>
        {
            Native.GetWindowThreadProcessId(window, out uint process);
            if (!processIds.Contains(process) || !Native.IsWindowVisible(window)) return true;
            var title = new StringBuilder(512);
            GetWindowText(window, title, title.Capacity);
            windows.Add(new { processId = process, title = title.ToString(), minimized = Native.IsIconic(window),
                window = Describe(window) });
            return true;
        }, IntPtr.Zero);
        return new { windows };
    }

    public static object Surfaces(Target target)
    {
        Validate(target, target.Window);
        var surfaces = new List<object> { Describe(target.Window) };
        EnumChildWindows(target.Window, (window, _) =>
        {
            if (surfaces.Count == 256) return false;
            Native.GetWindowThreadProcessId(window, out uint pid);
            if (pid == target.ProcessId) surfaces.Add(Describe(window));
            return true;
        }, IntPtr.Zero);
        return new { processId = target.ProcessId, surfaces };
    }

    static object Describe(IntPtr window)
    {
        GetClientRect(window, out var bounds);
        var origin = new Native.Point();
        ClientToScreen(window, ref origin);
        Native.GetWindowRect(window, out var frame);
        return new { handle = window.ToInt64(), windowClass = WindowClass(window),
            width = bounds.Right, height = bounds.Bottom, screenX = origin.X, screenY = origin.Y,
            frame = new { x = frame.Left, y = frame.Top, width = frame.Right - frame.Left, height = frame.Bottom - frame.Top },
            visible = Native.IsWindowVisible(window) };
    }

    public static async Task<object> Drag(Target target, IntPtr recipient, IReadOnlyList<Point> points)
    {
        var messages = DragMessages(points);
        return await Dispatch(target, recipient, messages);
    }

    public static async Task<object> VerifiedDrag(Target target, IntPtr recipient, IReadOnlyList<Point> points,
        Func<Task<WindowFrameWorker.Frame>> capture)
    {
        var messages = DragMessages(points);
        Validate(target, recipient);
        using var monitor = new FocusEventMonitor { TargetProcess = target.ProcessId };
        RequireBackground(target, monitor);
        var observation = new OperationObservation((int)target.ProcessId, target.Window);
        var baseline = await SampleFrame();
        await Task.Delay(100);
        if (await SampleFrame() != baseline)
            throw new InvalidOperationException("The verification region was already changing before the drag. Choose a stable region.");

        RequireBackground(target, monitor);
        var gesture = await Dispatch(target, recipient, messages);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(160);
            WindowFrameWorker.Frame after;
            try { after = await SampleFrame(); }
            catch (Exception e)
            {
                throw new InvalidOperationException($"The drag was queued, but the visual result could not be verified. {e.Message}", e);
            }
            if (!baseline.SameSize(after))
                throw new InvalidOperationException("The drag was queued, but the window changed size before verification.");
            if (after.Hash != baseline.Hash)
            {
                var observed = observation.Complete("", 0);
                return new { gesture, pixelsChanged = true, observed.ForegroundUnchanged,
                    observed.KeyboardFocusUnchanged, observed.CursorUnchanged };
            }
        }
        throw new InvalidOperationException("The drag was queued, but the selected pixels did not change. Inspect the target before repeating.");

        async Task<WindowFrameWorker.Frame> SampleFrame()
        {
            RequireBackground(target, monitor);
            var frame = await capture();
            observation.Sample();
            RequireBackground(target, monitor);
            return frame;
        }
    }

    public static Task<object> RightClick(Target target, IntPtr recipient, Point point) =>
        Dispatch(target, recipient, [new(RightDown, RightButton, point), new(RightUp, 0, point)]);

    public static Task<object> Hold(Target target, IntPtr recipient, Point point, int milliseconds) =>
        Dispatch(target, recipient, [new(LeftDown, LeftButton, point), new(LeftUp, 0, point)], milliseconds);

    public static Task<object> Scroll(Target target, IntPtr recipient, Point point, int steps, bool horizontal) =>
        Dispatch(target, recipient, [new(horizontal ? MouseHorizontalWheel : MouseWheel, (steps * 120) << 16, point)]);

    public static Task<object> Navigate(Target target, IntPtr recipient, Point? point, bool forward)
    {
        Validate(target, recipient);
        if (point == null)
        {
            if (!GetClientRect(recipient, out var bounds) || bounds.Right <= 0 || bounds.Bottom <= 0)
                throw new ArgumentException("Choose an input surface with a nonempty client area.");
            point = new Point(bounds.Right / 2, bounds.Bottom / 2);
        }
        return Dispatch(target, recipient, SideButtonMessages(point.Value, forward));
    }

    internal static Message[] SideButtonMessages(Point point, bool forward)
    {
        int sideButton = forward ? 2 : 1;
        int keyState = forward ? 0x0040 : 0x0020;
        int buttonWord = sideButton << 16;
        return [new(SideDown, buttonWord | keyState, point), new(SideUp, buttonWord, point)];
    }

    internal static Message[] DragMessages(IReadOnlyList<Point> points)
    {
        if (points.Count is < 2 or > 32 || points.Skip(1).All(point => point == points[0]))
            throw new ArgumentException("Supply 2 to 32 points spanning a nonzero drag.");
        var messages = new List<Message> { new(LeftDown, LeftButton, points[0]) };
        for (int i = 1; i < points.Count; i++)
        {
            Point from = points[i - 1], to = points[i];
            double dx = (double)to.X - from.X, dy = (double)to.Y - from.Y;
            int steps = (int)Math.Clamp(Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / 18), 1, 12);
            for (int step = 1; step <= steps; step++)
            {
                double fraction = (double)step / steps;
                var at = new Point((int)Math.Round(from.X + dx * fraction), (int)Math.Round(from.Y + dy * fraction));
                if (at != messages[^1].Position) messages.Add(new(MouseMove, LeftButton, at));
            }
        }
        messages.Add(new(LeftUp, 0, points[^1]));
        return messages.ToArray();
    }

    internal static Task<object> RunGesture(Target target, IntPtr recipient, string kind, Point start, Point end, int amount, CancellationToken token)
    {
        var messages = kind switch
        {
            "click" or "hold" => new Message[] { new(LeftDown, LeftButton, start), new(LeftUp, 0, start) },
            "right" => [new(RightDown, RightButton, start), new(RightUp, 0, start)],
            "drag" => DragMessages([start, end]),
            "scroll" => [new(MouseWheel, (amount * 120) << 16, start)],
            "back" or "forward" => SideButtonMessages(start, kind == "forward"),
            _ => throw new ArgumentException("Unsupported gesture.")
        };
        return Dispatch(target, recipient, messages, kind == "hold" ? amount : 0, token);
    }

    static async Task<object> Dispatch(Target target, IntPtr recipient, Message[] messages, int holdMilliseconds = 0,
        CancellationToken token = default)
    {
        uint thread = Validate(target, recipient);
        if (!GetClientRect(recipient, out var bounds))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (messages.Any(message => !InClient(message.Position, bounds.Right, bounds.Bottom)))
            throw new ArgumentException("Every point must be inside the selected surface's client area.");

        using var monitor = new FocusEventMonitor { TargetProcess = target.ProcessId };
        RequireBackground(target, monitor);
        var observation = new OperationObservation((int)target.ProcessId, target.Window);
        string[] aboveBefore = Native.ExternalWindowsAbove(target.Window).Split(',', StringSplitOptions.RemoveEmptyEntries);
        bool down = false;
        Point last = messages[0].Position;
        void CheckSurface()
        {
            token.ThrowIfCancellationRequested();
            if (!DesktopSession.HasInteractiveDesktop())
                throw new InvalidOperationException(I18n.T("Core.Locked"));
            if (Validate(target, recipient) != thread || !GetClientRect(recipient, out var current) ||
                current.Right != bounds.Right || current.Bottom != bounds.Bottom)
                throw new InvalidOperationException("The input surface changed during the gesture.");
            RequireBackground(target, monitor);
        }
        try
        {
            foreach (var message in messages)
            {
                CheckSurface();
                Post(recipient, message);
                last = message.Position;
                down = message.Id != messages[^1].Id;
                if (message.Id == LeftDown && holdMilliseconds > 0)
                {
                    var held = Stopwatch.StartNew();
                    while (held.ElapsedMilliseconds < holdMilliseconds)
                    {
                        await Task.Delay(Math.Min(25, Math.Max(1, holdMilliseconds - (int)held.ElapsedMilliseconds)), token);
                        CheckSurface();
                        observation.Sample();
                    }
                }
                else await Task.Delay(12, token);
                observation.Sample();
            }
        }
        finally
        {
            if (down && SameSurface(target, recipient, thread))
                Post(recipient, messages[^1] with { Position = last });
        }
        await Task.Delay(100);
        RequireBackground(target, monitor);
        var observed = observation.Complete("", 0);
        // A newly opened popup is expected above its owner. Existing windows retain their relative order.
        bool orderUnchanged = observed.WindowOrderUnchanged || (messages[0].Id == RightDown &&
            Native.ExternalWindowsAbove(target.Window).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Where(aboveBefore.Contains).SequenceEqual(aboveBefore));
        if (!observed.WindowStateUnchanged || !orderUnchanged)
            throw new InvalidOperationException("The target window state or stacking order changed during the gesture.");
        return new { postedMessages = messages.Length, recipient = recipient.ToInt64(),
            observed.ForegroundUnchanged, observed.KeyboardFocusUnchanged, observed.CursorUnchanged,
            observed.WindowStateUnchanged, windowOrderUnchanged = orderUnchanged,
            targetForegroundEvents = monitor.TargetForegroundEvents, targetAccessibilityFocusEvents = monitor.TargetFocusEvents - monitor.TargetForegroundEvents };
    }

    internal static bool InClient(Point point, int width, int height) =>
        point.X >= 0 && point.X < width && point.X <= short.MaxValue &&
        point.Y >= 0 && point.Y < height && point.Y <= short.MaxValue;

    static void Post(IntPtr recipient, Message message)
    {
        var point = new Native.Point { X = message.Position.X, Y = message.Position.Y };
        if (message.Id is MouseWheel or MouseHorizontalWheel && !ClientToScreen(recipient, ref point))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (point.X is < short.MinValue or > short.MaxValue || point.Y is < short.MinValue or > short.MaxValue)
            throw new ArgumentException("The scroll position is outside the range of Win32 screen coordinates.");
        int packed = (ushort)point.X | (point.Y << 16);
        if (!PostMessage(recipient, message.Id, new IntPtr(message.WParam), new IntPtr(packed)))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows rejected the background mouse message.");
    }

    internal static uint Validate(Target target, IntPtr recipient)
    {
        uint rootThread = Native.GetWindowThreadProcessId(target.Window, out uint rootPid);
        if (rootThread == 0 || rootPid != target.ProcessId || Native.GetAncestor(target.Window, 2) != target.Window)
            throw new ArgumentException("The top-level window no longer belongs to the supplied process. List its windows again.");
        uint thread = Native.GetWindowThreadProcessId(recipient, out uint pid);
        if (thread == 0 || pid != rootPid || Native.GetAncestor(recipient, 2) != target.Window)
            throw new ArgumentException("The input surface must belong to the selected window and process.");
        return thread;
    }

    static bool SameSurface(Target target, IntPtr recipient, uint thread) =>
        Native.GetWindowThreadProcessId(recipient, out uint pid) == thread && pid == target.ProcessId &&
        Native.GetAncestor(recipient, 2) == target.Window;

    static void RequireBackground(Target target, FocusEventMonitor monitor)
    {
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint foreground);
        var focus = Native.FocusSnapshot().Focus;
        Native.GetWindowThreadProcessId(focus, out uint keyboardOwner);
        if (foreground == target.ProcessId || keyboardOwner == target.ProcessId || monitor.TargetForegroundEvents != 0)
            throw new InvalidOperationException("The target has foreground or keyboard focus. Background input stopped.");
    }

    public static async Task<object> Menu(Target target, string? id, string? action)
    {
        uint thread = Validate(target, target.Window);
        return await ObserveAccessibleAction(target, cancellation => InspectMenu(target, thread, id, action, cancellation));
    }

    static async Task<object> ObserveAccessibleAction(Target target, Func<CancellationToken, object> action)
    {
        using var monitor = new FocusEventMonitor { TargetProcess = target.ProcessId };
        RequireBackground(target, monitor);
        var observation = new OperationObservation((int)target.ProcessId, target.Window);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        object result;
        try
        {
            result = await Task.Run(() => action(deadline.Token)).WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("The application did not confirm the accessible operation. Inspect the window before trying again.");
        }
        await Task.Delay(100);
        RequireBackground(target, monitor);
        var observed = observation.Complete("", 0);
        return new { result, observed.ForegroundUnchanged, observed.KeyboardFocusUnchanged, observed.CursorUnchanged,
            targetForegroundEvents = monitor.TargetForegroundEvents, targetAccessibilityFocusEvents = monitor.TargetFocusEvents - monitor.TargetForegroundEvents };
    }

    static object InspectMenu(Target target, uint thread, string? id, string? action, CancellationToken cancellation)
    {
        var roots = new List<IntPtr> { target.Window };
        EnumWindows((window, _) =>
        {
            uint windowThread = Native.GetWindowThreadProcessId(window, out uint pid);
            if (window != target.Window && pid == target.ProcessId && windowThread == thread && Native.IsWindowVisible(window))
                roots.Add(window);
            return true;
        }, IntPtr.Zero);

        var menuType = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Menu);
        var itemType = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem);
        var items = new Dictionary<string, AutomationElement>();
        foreach (IntPtr window in roots)
        {
            cancellation.ThrowIfCancellationRequested();
            var root = AutomationElement.FromHandle(window);
            if (root.Current.ControlType == ControlType.Menu || WindowClass(window) == "#32768")
                AddItems(root);
            else if (window == target.Window)
                foreach (AutomationElement menu in root.FindAll(TreeScope.Descendants, menuType))
                    if (!menu.Current.IsOffscreen) AddItems(menu);
        }

        void AddItems(AutomationElement menu)
        {
            foreach (AutomationElement item in menu.FindAll(TreeScope.Descendants, itemType))
            {
                if (item.Current.IsOffscreen || item.Current.ProcessId != (int)target.ProcessId) continue;
                if (item.GetRuntimeId() is { Length: > 0 } runtimeId)
                    items.TryAdd(string.Join(".", runtimeId), item);
            }
        }

        if (id == null)
            return new { items = items.Select(item => new { id = item.Key, name = item.Value.Current.Name,
                enabled = item.Value.Current.IsEnabled,
                canInvoke = item.Value.TryGetCurrentPattern(InvokePattern.Pattern, out _),
                canExpand = item.Value.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out _) }).ToArray() };
        if (!items.TryGetValue(id, out var selected) || !selected.Current.IsEnabled)
            throw new ArgumentException("Choose an enabled item from the currently open menu.");
        switch (action)
        {
            case "invoke" when selected.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke):
                CheckAccessibleAction(target, cancellation);
                ((InvokePattern)invoke).Invoke();
                break;
            case "expand" when selected.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand):
                CheckAccessibleAction(target, cancellation);
                ((ExpandCollapsePattern)expand).Expand();
                break;
            case "collapse" when selected.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var collapse):
                CheckAccessibleAction(target, cancellation);
                ((ExpandCollapsePattern)collapse).Collapse();
                break;
            default:
                throw new InvalidOperationException("The menu item does not expose the requested action.");
        }
        return new { item = id, action };
    }

    static void CheckAccessibleAction(Target target, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Validate(target, target.Window);
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint foreground);
        if (foreground == target.ProcessId) throw new InvalidOperationException("The target is no longer in the background.");
    }

    static string WindowClass(IntPtr window)
    {
        var name = new StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    delegate bool EnumWindowProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, EnumWindowProc callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("user32.dll", SetLastError = true)] static extern bool GetClientRect(IntPtr window, out Native.Rect bounds);
    [DllImport("user32.dll", SetLastError = true)] static extern bool ClientToScreen(IntPtr window, ref Native.Point point);
    [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessage(IntPtr window, uint message, IntPtr keys, IntPtr point);
}
