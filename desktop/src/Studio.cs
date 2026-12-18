using System.IO;
using System.Windows.Interop;
using BackgroundAutomation;

namespace Duet;
internal static partial class Studio
{
    public static async Task Run(string mode,string dir)
    {
        Directory.CreateDirectory(dir);
        var example=Path.Combine(dir,I18n.T("Logic.ExampleFolder"));
        Directory.CreateDirectory(example);
        Desktop.ExtractExample(example);
        if(mode=="--studio-take"){
            await Take(dir,example);
            return;
        }
        if(mode!="--studio-home")throw new ArgumentException(I18n.T("Logic.UnknownCapture"));
        var desktop=new Desktop{ShowActivated=false};
        desktop.Show();
        try{
            IntPtr handle=new WindowInteropHelper(desktop).Handle;
            using var camera=new WindowTarget(new(handle,(uint)Environment.ProcessId,"Duet"),2400);
            await Task.Delay(950);
            var shot=await camera.Observe(default);
            File.WriteAllBytes(Path.Combine(dir,"desktop.png"),Convert.FromBase64String(shot.Png));
        }finally{desktop.Close();}
    }
}
