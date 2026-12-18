using I18n = Duet.I18n;
using System;
using System.Runtime.InteropServices;

namespace BackgroundAutomation;

// Install only in the private STA worker. If Office explicitly declines an incoming
// COM call while busy, OLE can wait briefly before dispatching that individual call.
// Never replay a document operation, timeout, or a call with an unknown outcome.
[ComVisible(true),Guid("00000016-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOfficeCallFilter
{
    [PreserveSig] int HandleInComingCall(int type,IntPtr task,int ticks,IntPtr info);
    [PreserveSig] int RetryRejectedCall(IntPtr task,int ticks,int reason);
    [PreserveSig] int MessagePending(IntPtr task,int ticks,int type);
}

[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
internal sealed class OfficeCalls : IOfficeCallFilter, IDisposable
{
    [DllImport("ole32.dll")] static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] static extern void OleUninitialize();
    [DllImport("ole32.dll")] static extern int CoRegisterMessageFilter(IOfficeCallFilter? filter,out IOfficeCallFilter? old);
    readonly IOfficeCallFilter? previous;
    readonly bool initialized,registered;

    public OfficeCalls()
    {
        initialized=OleInitialize(IntPtr.Zero)>=0;
        if (initialized) registered=CoRegisterMessageFilter(this,out previous)>=0;
    }
    public int HandleInComingCall(int type,IntPtr task,int ticks,IntPtr info)=>0;
    public int RetryRejectedCall(IntPtr task,int ticks,int reason)=>reason is 1 or 2 && ticks<1500 ? 150 : -1;
    public int MessagePending(IntPtr task,int ticks,int type)=>2;
    public static string Message(Exception error) => error.HResult is unchecked((int)0x80010001) or unchecked((int)0x8001010A)
        ? I18n.T("Core.OfficeBusy") : error.Message;
    public void Dispose()
    {
        if (registered) CoRegisterMessageFilter(previous,out _);
        if (initialized) OleUninitialize();
    }
}
