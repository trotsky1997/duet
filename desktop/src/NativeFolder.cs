using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using BackgroundAutomation;

namespace Duet;

// Shell automation is bound to one newly-created folder view. Never close an existing view.
internal sealed class NativeFolder : IDisposable
{
    public IntPtr Handle { get; }
    public string DirectoryPath { get; }
    readonly bool capture;
    NativeFolder(IntPtr handle,string directory,bool studio)
    {
        Handle=handle;DirectoryPath=directory;capture=studio;
    }
    static void WithViews(Action<dynamic> action)
    {
        object shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true)!)!;
        try{
            object views=((dynamic)shell).Windows();
            try{
                for(int i=0;i<(int)((dynamic)views).Count;i++){
                    object? view=((dynamic)views).Item(i);
                    if(view==null)continue;
                    try {action(view);}catch(COMException){} finally{Marshal.ReleaseComObject(view);}
                }
            }finally{Marshal.ReleaseComObject(views);}
        }finally{Marshal.ReleaseComObject(shell);}
    }
    static bool Same(dynamic win,string path)
    {
        string? address=(string?)win.LocationURL;
        return Uri.TryCreate(address,UriKind.Absolute,out var parsed)&&parsed.IsFile&&
            string.Equals(Path.TrimEndingDirectorySeparator(parsed.LocalPath),path,StringComparison.OrdinalIgnoreCase);
    }
    public static async Task<NativeFolder> Open(string dir,bool studio)
    {
        var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        if(!Directory.Exists(path)||path.StartsWith(@"\\"))
            throw new InvalidOperationException(I18n.T("Core.LocalFolder"));
        var existing=new HashSet<long>();
        WithViews(w=>existing.Add((long)w.HWND));
        var launch=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){
            UseShellExecute=false,Arguments="/n,\""+path+"\""};
        Process.Start(launch)?.Dispose();
        long found=0;
        for(int i=0;i<62&&found==0;i++){
            await Task.Delay(140);
            WithViews(w=>{
                long h=(long)w.HWND;
                if(!existing.Contains(h)&&Same(w,path))found=h;
            });
        }
        if(found==0)throw new InvalidOperationException(I18n.T("Core.NoExplorer"));
        if(studio)Native.SetWindowPos((IntPtr)found,IntPtr.Zero,24,30,1392,1168,16|64);
        if(studio)WithViews(w=>{
            if((long)w.HWND!=found||!Same(w,path))return;
            try{w.Document.CurrentViewMode=1;w.Document.IconSize=128;}catch(Exception){}
        });
        return new((IntPtr)found,path,studio);
    }
    public bool Select(string file)
    {
        if(!string.Equals(Path.GetDirectoryName(file),DirectoryPath,StringComparison.OrdinalIgnoreCase))return false;
        bool selected=false;
        WithViews(w=>{
            if((long)w.HWND!=Handle.ToInt64()||!Same(w,DirectoryPath))return;
            dynamic folder=w.Document;
            dynamic item=folder.Folder.ParseName(Path.GetFileName(file));
            if(item!=null) {
                folder.SelectItem(item,1|4|8);
                selected=true;
            }
        });
        return selected;
    }
    public void Dispose()
    {
        if(!capture)return;
        try{
            var matches=new List<bool>();
            WithViews(w=>{if((long)w.HWND==Handle.ToInt64())matches.Add(Same(w,DirectoryPath));});
            if(matches.Count==1&&matches[0])
                WithViews(w=>{if((long)w.HWND==Handle.ToInt64()&&Same(w,DirectoryPath))w.Quit();});
        }catch(COMException){}
    }
}
