using I18n = Duet.I18n;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace BackgroundAutomation;

internal static class LiveOffice
{
    // Only the isolated capture windows get a fixed position. The user session
    // retains native Office layout. Never send mouse or keyboard input.
    public static IntPtr Place(int value,bool studio)
    {
        var hwnd=Native.GetAncestor((IntPtr)(long)(uint)value,2);
        if(hwnd==IntPtr.Zero) throw new InvalidOperationException(I18n.T("Core.NoOfficeWindow"));
        const uint SWP_NOACTIVATE=16,SWP_SHOWWINDOW=64;
        if(studio&&!Native.SetWindowPos(hwnd,IntPtr.Zero,24,30,1392,1168,SWP_NOACTIVATE|SWP_SHOWWINDOW))
            throw new InvalidOperationException(I18n.T("Core.NoPosition"));
        return hwnd;
    }
}
internal sealed partial class ExcelComWorker
{
    bool handedToUser;
    object DisplayOffice(JsonElement options)
    {
        bool studio=options.GetProperty("studio").GetBoolean();
        dynamic app=application!;
        dynamic book=workbook!;
        app.WindowState=-4143;
        object windows=book.Windows;
        try {
            object window=((dynamic)windows)[1];
            try {
                dynamic win=window;
                var hwnd=LiveOffice.Place((int)win.Hwnd,studio);
                app.Visible=true;
                handedToUser=!studio;
                if(handedToUser){app.EnableEvents=true;app.DisplayAlerts=true;}
                if(studio) { win.Zoom=100; app.ScreenUpdating=true; LiveOffice.Place((int)win.Hwnd,true); }
                return new {handle=hwnd.ToInt64()};
            } finally { Release(window); }
        } finally { Release(windows); }
    }
}
internal sealed partial class WordComWorker
{
    bool handedToUser;
    object DisplayOffice(JsonElement options)
    {
        bool studio=options.GetProperty("studio").GetBoolean();
        dynamic app=Application!;
        dynamic doc=Item!;
        object windows=doc.Windows;
        try {
            if(studio) { try {app.WindowState=0;}catch(COMException){} }
            object window=(int)((dynamic)windows).Count==0 ? ((dynamic)windows).Add() : ((dynamic)windows)[1];
            try {
                dynamic win=window;
                if(studio) LiveOffice.Place((int)win.Hwnd,true);
                app.Visible=true;
                win.Visible=true;
                handedToUser=!studio;
                if(handedToUser)app.DisplayAlerts=-1;
                var hwnd=LiveOffice.Place((int)win.Hwnd,studio);
                if(studio) { try{win.View.Zoom.Percentage=92;}catch(COMException){} LiveOffice.Place((int)win.Hwnd,true); }
                return new {handle=hwnd.ToInt64()};
            } finally { Release(window); }
        } finally { Release(windows); }
    }
}
