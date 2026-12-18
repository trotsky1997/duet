using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;
using BackgroundAutomation;
using WinRT;

namespace Duet;

internal record WindowChoice(IntPtr Handle, uint Pid, string Title)
{
    public override string ToString() => Title;
}

internal static class WindowInput
{
    delegate bool EnumProc(IntPtr window, IntPtr value);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr hwnd, Native.Point point, uint flags);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref Native.Point point);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Native.Rect result, int bytes);

    public static List<WindowChoice> List()
    {
        List<WindowChoice> result = [];
        EnumWindows((hwnd, _) =>
        {
            Native.GetWindowThreadProcessId(hwnd,out uint pid);
            if (pid == Environment.ProcessId || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return true;
            var title = new StringBuilder(260);
            GetWindowText(hwnd,title,title.Capacity);
            if (title.Length > 0 && title.ToString() != "Program Manager")
                result.Add(new(hwnd,pid,title.ToString()));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static bool Owned(IntPtr hwnd)
    {
        if (Native.GetWindowThreadProcessId(hwnd,out uint pid) == 0) return true;
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(),out uint active);
        if (active == pid) return true;
        try
        {
            Native.GetWindowThreadProcessId(Native.FocusSnapshot().Focus,out uint focus);
            return focus == pid;
        }
        catch (Win32Exception) { return true; }
    }

    public static Native.Rect Bounds(IntPtr window)
    {
        if (DwmGetWindowAttribute(window, 9, out var bounds, 16) < 0 && !Native.GetWindowRect(window,out bounds))
            throw new InvalidOperationException(I18n.T("Core.WindowClosed"));
        return bounds;
    }

    internal static (IntPtr Surface, BackgroundMouse.Point Start, BackgroundMouse.Point End)
        Locate(IntPtr hwnd, uint pid, Act a, Scene scene)
    {
        var target = new BackgroundMouse.Target(hwnd,pid);
        BackgroundMouse.Validate(target,hwnd);
        IntPtr surface = hwnd;
        var origin = Bounds(hwnd);
        if (origin.Right - origin.Left != scene.Width || origin.Bottom - origin.Top != scene.Height)
            throw new InvalidOperationException(I18n.T("Core.Resized"));
        BackgroundMouse.Point Local(int x,int y)
        {
            var point = new Native.Point { X = x + origin.Left, Y = y + origin.Top };
            if (!ScreenToClient(surface,ref point)) throw new InvalidOperationException(I18n.T("Core.Coordinates"));
            return new(point.X,point.Y);
        }
        for (int depth = 0; depth < 24; depth++)
        {
            var p = Local(a.X, a.Y);
            IntPtr child = ChildWindowFromPointEx(surface,new Native.Point { X = p.X, Y = p.Y },7);
            if (child == IntPtr.Zero || child == surface) break;
            BackgroundMouse.Validate(target, child);
            surface = child;
        }
        return (surface,Local(a.X,a.Y),a.Kind == "drag" ? Local(a.X2,a.Y2) : default);
    }

    public static async Task Post(IntPtr hwnd, uint pid, Act a, Scene scene, CancellationToken token)
    {
        var hit = Locate(hwnd,pid,a,scene);
        await BackgroundMouse.RunGesture(new(hwnd,pid),hit.Surface,a.Kind,hit.Start,hit.End,a.X2,token);
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]
    static extern IntPtr GetStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]
    static extern IntPtr ReadText(IntPtr hwnd,uint msg,IntPtr length,StringBuilder buffer,uint flags,uint timeout,out IntPtr result);
    public static bool Fill(WindowChoice target,Act action,Scene scene,CancellationToken token)
    {
        var (edit,_,_) = Locate(target.Handle,target.Pid,action,scene);
        var buffer = new StringBuilder(256);
        GetClassName(edit,buffer,buffer.Capacity);
        string type = buffer.ToString();
        const long restricted = 0x20 | 0x800 | 0x08000000; // Password, read-only or disabled.
        if (!(type.Equals("Edit",StringComparison.OrdinalIgnoreCase) ||
              type.StartsWith("WindowsForms10.EDIT.",StringComparison.OrdinalIgnoreCase)) ||
            (GetStyle(edit,-16).ToInt64() & restricted) != 0)
            throw new InvalidOperationException(I18n.T("Core.NoEdit"));
        if (Owned(target.Handle) || !DesktopSession.HasInteractiveDesktop())
            throw new InvalidOperationException(I18n.T("Core.InputStopped"));
        BackgroundMouse.Validate(new(target.Handle,target.Pid),edit);
        token.ThrowIfCancellationRequested();
        if (Native.SendMessageTimeout(edit,0x000C,0,action.Value,2,600,out var ok)==0 || ok==0)
            throw new InvalidOperationException(I18n.T("Core.Unverified"));
        var read = new StringBuilder(action.Value.Length+2);
        return ReadText(edit,0x000D,read.Capacity,read,2,600,out _)!=0 && read.ToString()==action.Value && !Owned(target.Handle);
    }
}

internal sealed class WindowTarget : ITarget
{
    readonly WindowChoice choice;
    readonly IDirect3DDevice device;
    readonly GraphicsCaptureItem item;
    readonly Direct3D11CaptureFramePool pool;
    readonly GraphicsCaptureSession session;
    readonly TaskCompletionSource<Scene> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly SemaphoreSlim reading = new(1);
    const DirectXPixelFormat Format = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    SizeInt32 size;
    long lastFrame;
    int pending;
    volatile Scene? latest;
    volatile bool disposed;
    volatile bool closed;
    public string Title => choice.Title;
    public string Kind => "window";
    public IntPtr Window => choice.Handle;
    public bool UserOwnsInput => WindowInput.Owned(Window);
    public long Frames { get; private set; }

    readonly int captureEdge;
    public event Action<Scene>? NewFrame;
    public WindowTarget(WindowChoice target, int maxEdge=1280)
    {
        captureEdge=maxEdge;
        choice = target;
        BackgroundMouse.Validate(new(Window,choice.Pid),Window);
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException(I18n.T("Core.NoCapture"));
        item = CaptureNative.Item(Window);
        size = item.Size;
        device = CaptureNative.Device();
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device,Format,2,size);
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        item.Closed += Closed;
        pool.FrameArrived += Arrived;
        try { session.StartCapture(); }
        catch { Dispose(); throw; }
    }

    void Closed(GraphicsCaptureItem sender, object args) => closed = true;
    async void Arrived(Direct3D11CaptureFramePool source, object args)
    {
        if (disposed) return;
        Interlocked.Exchange(ref pending,1);
        if (!reading.Wait(0)) return;
        try
        {
            int delay = (int)Math.Max(0,62-(Environment.TickCount64-lastFrame));
            if (delay > 0) await Task.Delay(delay);
            if (disposed) return;
            Interlocked.Exchange(ref pending,0);
            using var frame = source.TryGetNextFrame();
            if (frame == null || disposed || Native.IsIconic(Window)) return;
            if (size.Width != frame.ContentSize.Width || size.Height != frame.ContentSize.Height)
            {
                size = frame.ContentSize;
                if (size.Width > 0 && size.Height > 0) source.Recreate(device,Format,2,size);
                latest = null;
                return;
            }
            lastFrame = Environment.TickCount64;
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            if (width <= 0 || height <= 0 || (long)width * height > 33554432) return;
            var buffer = new Windows.Storage.Streams.Buffer((uint)(width*height*4));
            bitmap.CopyToBuffer(buffer);
            CryptographicBuffer.CopyToByteArray(buffer, out var pixels);
            // WGC can supply a transparent placeholder before a surface is rendered.
            // Invalidate the previous picture instead of admitting gestures against it.
            if (!pixels.AsSpan().ContainsAnyExcept((byte)0)) { latest = null; return; }
            string stamp = Convert.ToHexString(SHA256.HashData(pixels))[..20];
            if (disposed) return;
            Frames++;
            if (stamp == latest?.Stamp) return;
            BitmapSource view = BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
            double scale = Math.Min(1,(double)captureEdge / Math.Max(width,height));
            if (scale < 1) view = new TransformedBitmap(view,new ScaleTransform(scale,scale));
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(view));
            encoder.Save(stream);
            latest = new Scene(width,height,[],Convert.ToBase64String(stream.ToArray()),stamp,Handle:Window.ToInt64());
            first.TrySetResult(latest);
            NewFrame?.Invoke(latest);
        }
        catch (Exception ex) { if (!disposed) { latest = null; first.TrySetException(ex); } }
        finally
        {
            reading.Release();
            if (Volatile.Read(ref pending) != 0 && !disposed) Arrived(source,args);
        }
    }

    public async Task<Scene> Observe(CancellationToken token)
    {
        if (closed || disposed) throw new InvalidOperationException(I18n.T("Core.TargetClosed"));
        BackgroundMouse.Validate(new(Window,choice.Pid),Window);
        if (latest == null && !first.Task.IsCompleted)
            await first.Task.WaitAsync(TimeSpan.FromSeconds(5),token);
        var view = latest ?? throw new InvalidOperationException(I18n.T("Core.AwaitFrame"));
        var bounds = WindowInput.Bounds(Window);
        if (Native.IsIconic(Window) || !Native.IsWindowVisible(Window) ||
            bounds.Right - bounds.Left != view.Width || bounds.Bottom - bounds.Top != view.Height)
            return view with { Stale = true };
        return view;
    }

    public async Task<Receipt> Apply(Act action, Scene before, CancellationToken token)
    {
        action.Check(before, Kind);
        var now = await Observe(token);
        if (now.Stale || now.Stamp != before.Stamp || UserOwnsInput)
            throw new InvalidOperationException(I18n.T("Core.FrameChanged"));
        if (action.Kind == "fill")
        {
            bool confirmed = await Task.Run(() => WindowInput.Fill(choice,action,before,token),token);
            await Task.Delay(160,token);
            return new(await Observe(token),confirmed,confirmed ? I18n.T("Core.VerifiedText") : I18n.T("Core.CheckText"));
        }
        await WindowInput.Post(Window,choice.Pid,action,before,token);
        var after = await Observe(token);
        for (int i=0; i < 5 && after.Stamp == before.Stamp; i++)
        {
            await Task.Delay(80,token);
            after = await Observe(token);
        }
        string note = after.Stamp == before.Stamp ? I18n.T("Core.NoDifference") : I18n.T("Core.NewFrame");
        return new(after,false,I18n.T("Core.CheckAction", note));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pool.FrameArrived -= Arrived;
        item.Closed -= Closed;
        session.Dispose();
        _ = ReleaseResources();
    }
    async Task ReleaseResources()
    {
        await reading.WaitAsync();
        pool.Dispose();
        device.Dispose();
        reading.Release();
    }
}

internal static class CaptureNative
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop { IntPtr CreateForWindow(IntPtr hwnd, ref Guid iid); }

    [DllImport("combase.dll", CharSet=CharSet.Unicode)]
    static extern int WindowsCreateString(string value, int length, out IntPtr result);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr result);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software,
        uint flags, IntPtr levels, uint count, uint version, out IntPtr device, out uint level, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);

    public static GraphicsCaptureItem Item(IntPtr hwnd)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(name,name.Length,out var str));
        var iid = typeof(IGraphicsCaptureItemInterop).GUID;
        IntPtr factory;
        try { Marshal.ThrowExceptionForHR(RoGetActivationFactory(str,ref iid,out factory)); }
        finally { WindowsDeleteString(str); }
        try
        {
            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
            var itemId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            IntPtr pointer = interop.CreateForWindow(hwnd,ref itemId);
            try { return MarshalInterface<GraphicsCaptureItem>.FromAbi(pointer); }
            finally { Marshal.Release(pointer); }
        }
        finally { Marshal.Release(factory); }
    }

    public static IDirect3DDevice Device()
    {
        int hr = D3D11CreateDevice(0,1,0,32,0,0,7,out var d3d,out _,out var context);
        if (hr < 0) Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,5,0,32,0,0,7,out d3d,out _,out context));
        Marshal.Release(context);
        var iid = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
        IntPtr dxgi, device;
        try { Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d,in iid,out dxgi)); }
        finally { Marshal.Release(d3d); }
        try { Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out device)); }
        finally { Marshal.Release(dxgi); }
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(device); }
        finally { Marshal.Release(device); }
    }
}
