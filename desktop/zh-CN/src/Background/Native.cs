using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BackgroundAutomation;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X; public int Y; }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect bounds);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr window);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [StructLayout(LayoutKind.Sequential)] public struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Blend { public byte Operation, Flags, Alpha, Format; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destDC, ref Point dest, ref Size size, IntPtr sourceDC, ref Point source, uint key, ref Blend blend, uint flags);
    public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string text, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct GuiThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRectangle;
    }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    public static GuiThreadInfo FocusSnapshot()
    {
        uint thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info)) throw new System.ComponentModel.Win32Exception();
        return info;
    }
    public static string ExternalWindowsAbove(IntPtr window)
    {
        var list = new System.Collections.Generic.List<long>();
        for (var above = GetWindow(window, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
        {
            GetWindowThreadProcessId(above, out uint pid);
            if (pid != (uint)Environment.ProcessId && IsWindowVisible(above)) list.Add(above.ToInt64());
        }
        return string.Join(",", list);
    }
    public static bool IsAbove(IntPtr first, IntPtr second)
    {
        for (var above = GetWindow(second, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
            if (above == first) return true;
        return false;
    }
}

internal sealed record OperationResult(string Text, int Count, bool CursorUnchanged, bool ForegroundUnchanged, bool KeyboardFocusUnchanged, bool CaretOwnerUnchanged, bool CaretObservable, bool TargetWasInBackground, bool WasMinimized, bool WindowStateUnchanged, bool WindowOrderUnchanged);

// Out-of-context hooks run on the UI message loop. Track transient activation
// and focus events for the target and overlay, without recording typed content.
internal sealed class FocusEventMonitor : IDisposable
{
    readonly Native.WinEventProc callback;
    readonly IntPtr foregroundHook, focusHook;
    public uint TargetProcess;
    public IntPtr OverlayWindow { get; set; }
    public IntPtr PreviewWindow { get; set; }
    public int TargetFocusEvents { get; private set; }
    public int TargetForegroundEvents { get; private set; }
    public int OverlayFocusEvents { get; private set; }
    public int PreviewFocusEvents { get; private set; }
    public string EventDetails { get; private set; } = "";
    public FocusEventMonitor()
    {
        callback = (_, evt, window, _, _, _, _) =>
        {
            if (window == IntPtr.Zero) return;
            Native.GetWindowThreadProcessId(window, out uint pid);
            if (TargetProcess != 0 && pid == TargetProcess)
            {
                TargetFocusEvents++;
                if (evt == 3) TargetForegroundEvents++;
                EventDetails += $"target event={evt:X}, window={window}; ";
            }
            if (OverlayWindow != IntPtr.Zero && window == OverlayWindow)
            {
                OverlayFocusEvents++;
                EventDetails += $"event={evt:X}, foreground={Native.GetForegroundWindow()}, focus={Native.FocusSnapshot().Focus}; ";
            }
            if (PreviewWindow != IntPtr.Zero && window == PreviewWindow) PreviewFocusEvents++;
        };
        foregroundHook = Native.SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
        focusHook = Native.SetWinEventHook(0x8005, 0x8005, IntPtr.Zero, callback, 0, 0, 0);
        if (foregroundHook == IntPtr.Zero || focusHook == IntPtr.Zero)
        { Dispose(); throw new System.ComponentModel.Win32Exception(); }
    }
    public void Dispose()
    {
        if (foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(foregroundHook);
        if (focusHook != IntPtr.Zero) Native.UnhookWinEvent(focusHook);
        GC.KeepAlive(callback);
    }
}

internal sealed class OperationObservation
{
    readonly IntPtr window, foreground;
    readonly Native.GuiThreadInfo focus;
    readonly Native.Point cursor;
    readonly bool minimized, background;
    readonly string windowsAbove;
    bool cursorUnchanged = true, foregroundUnchanged = true;
    bool keyboardFocusUnchanged = true, caretOwnerUnchanged = true;

    public OperationObservation(int targetProcess, IntPtr window)
    {
        this.window = window;
        foreground = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(foreground, out uint foregroundPid);
        Native.GetCursorPos(out cursor);
        focus = Native.FocusSnapshot();
        minimized = Native.IsIconic(window);
        windowsAbove = Native.ExternalWindowsAbove(window);
        background = foregroundPid != (uint)targetProcess;
    }

    public void Sample()
    {
        Native.GetCursorPos(out var current);
        var currentFocus = Native.FocusSnapshot();
        cursorUnchanged &= cursor.X == current.X && cursor.Y == current.Y;
        foregroundUnchanged &= foreground == Native.GetForegroundWindow();
        keyboardFocusUnchanged &= focus.Focus == currentFocus.Focus;
        caretOwnerUnchanged &= focus.Caret == currentFocus.Caret;
    }

    public OperationResult Complete(string text, int count)
    {
        Sample();
        return new OperationResult(text, count, cursorUnchanged, foregroundUnchanged, keyboardFocusUnchanged,
            caretOwnerUnchanged, focus.Caret != IntPtr.Zero, background, minimized,
            minimized == Native.IsIconic(window), windowsAbove == Native.ExternalWindowsAbove(window));
    }
}
