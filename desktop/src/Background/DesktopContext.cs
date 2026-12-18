using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BackgroundAutomation;

internal sealed class DesktopSession : NativeWindow, IDisposable
{
    public bool Locked { get; private set; }
    public bool Registered { get; }
    public event Action<bool>? LockChanged;

    public DesktopSession()
    {
        CreateHandle(new CreateParams());
        Registered = WTSRegisterSessionNotification(Handle, 0);
        Locked = ReadLockState() == true;
    }

    protected override void WndProc(ref Message message)
    {
        const int sessionChange = 0x02B1, sessionLock = 7, sessionUnlock = 8;
        if (message.Msg == sessionChange && message.WParam.ToInt32() is sessionLock or sessionUnlock)
        {
            bool expected = message.WParam.ToInt32() == sessionLock;
            if (ReadLockState() == expected && Locked != expected)
            {
                Locked = expected;
                LockChanged?.Invoke(Locked);
            }
        }
        base.WndProc(ref message);
    }

    public static bool? ReadLockState()
    {
        const int currentSession = -1, sessionInfoEx = 25;
        if (!WTSQuerySessionInformation(IntPtr.Zero, currentSession, sessionInfoEx, out var info, out int bytes))
            return null;
        try
        {
            // WTSINFOEXW aligns the level-1 union to eight bytes.
            if (bytes < 20 || Marshal.ReadInt32(info) != 1) return null;
            return Marshal.ReadInt32(info, 16) switch { 0 => true, 1 => false, _ => null };
        }
        finally { WTSFreeMemory(info); }
    }

    public static bool HasInteractiveDesktop()
    {
        var desktop = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var name = new StringBuilder(64);
            return GetUserObjectInformation(desktop, 2, name, name.Capacity * 2, out _) &&
                string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }

    public void Dispose()
    {
        if (Registered) WTSUnRegisterSessionNotification(Handle);
        DestroyHandle();
    }

    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr window);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
    static extern bool WTSQuerySessionInformation(IntPtr server, int session, int type, out IntPtr info, out int bytes);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetUserObjectInformation(IntPtr desktop, int index, StringBuilder buffer, int bytes, out int needed);
}
