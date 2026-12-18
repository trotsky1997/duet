global using System;
global using System.Threading;
global using System.Threading.Tasks;
using System.IO;
using System.Windows;
using BackgroundAutomation;

namespace Duet;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A per-launch override must never change the persisted selection.
        string? language = null;
        if (args is ["--lang", ..])
        {
            if (args.Length < 2 || !I18n.IsSupported(args[1])) return 2;
            language = args[1];
            args = args[2..];
        }
        I18n.Initialize(language);
        if (args is ["--office-com-worker", "Excel"]) { ExcelComWorker.Run(); return 0; }
        if (args is ["--office-com-worker", "PowerPoint" or "Word" or "Explorer"]) { OfficeComWorker.Run(args[1]); return 0; }
        if (args is ["--window-frame-worker"]) { WindowFrameWorker.Run(); return 0; }
        if (args is ["--mcp"] or ["--mcp",_])
        {
            OfficeBridge.Run(args.Length == 2 ? Source(args[1]) : null).GetAwaiter().GetResult();
            return 0;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        I18n.Install(app.Resources);
        if (args is ["--verify-i18n", var result])
            return LocaleVerification.Run(result);
        if (args is [string stage, string output] && stage is "--studio-take" or "--studio-home")
        {
            app.Startup += async (_,_) => {
                try { await Studio.Run(stage,Path.GetFullPath(output)); app.Shutdown(0); }
                catch(Exception ex) { File.WriteAllText(Path.Combine(output,"error.txt"),ex.ToString()); app.Shutdown(1); }
            };
        }
        else if (args is [string mode, string report] && mode.StartsWith("--verify"))
        {
            app.Startup += async (_, _) =>
            {
                try { await Verification.Run(mode, report); app.Shutdown(0); }
                catch (Exception ex) { File.WriteAllText(report, ex.ToString()); app.Shutdown(1); }
            };
        }
        else if(args.Length==0 || args is ["--desktop"] or ["--demo"] or ["--desktop",_])
        {
            app.Startup+=async (_,_)=>{
                var window=new Desktop();
                window.Show();
                if(args is ["--demo"])await window.Connect("",true);
                if(args is ["--desktop",var target])await window.Connect(Source(target));
            };
        }
        else
        {
            string? file = args is [var path] && path!="--classic" ? Source(path) : null;
            app.Startup += (_, _) => new Panel(file).Show();
        }
        return app.Run();
    }

    static string Source(string input)=>input switch
    {
        "--word" or "word"=>"word", "--excel" or "excel"=>"excel", "--ppt" or "ppt"=>"ppt",
        _=>Path.GetFullPath(input)
    };
}
