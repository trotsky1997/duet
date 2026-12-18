using BackgroundAutomation;
using System.IO;
using System.Collections.Generic;
using System.Windows.Interop;
using System.Diagnostics;
using System.Linq;
using System.Windows;
namespace Duet;

internal static partial class Studio
{
    // Each .png is a real WGC frame of a new top-level HWND. Record only changes;
    // the muxer reads the hardware clock values, without tweening or time scaling.
    sealed class Camera:IDisposable
    {
        readonly WindowTarget source;
        readonly CallAudio time;
        readonly string folder;
        readonly object sync=new();
        bool closed;
        public int Count;
        public Camera(string dir,IntPtr handle,string name,CallAudio audio)
        {
            Native.GetWindowThreadProcessId(handle,out uint pid);
            var exe=Process.GetProcessById((int)pid).ProcessName;
            time=audio;
            time.Log("window",$"{name} {exe} · PID {pid} · HWND {handle}");
            folder=Path.Combine(dir,name);
            Directory.CreateDirectory(folder);
            source=new WindowTarget(new(handle,pid,name),3000);
            source.NewFrame+=Write;
        }
        void Write(Scene frame)
        {
            lock(sync){
                if(closed)return;
                long t=time.Milliseconds;
                File.WriteAllBytes(Path.Combine(folder,$"{t:00000000}.png"),Convert.FromBase64String(frame.Png));
                Count++;
            }
        }
        public async Task Start(){
            var initial=await source.Observe(default);
            if(Count==0)Write(initial);
            time.Log("capture",Path.GetFileName(folder)+" "+initial.Width+"x"+initial.Height);
        }
        public void Dispose(){lock(sync)closed=true;source.NewFrame-=Write;source.Dispose();}
    }

    static async Task Take(string dir,string example)
    {
        if(File.Exists(Path.Combine(dir,"events.jsonl")))throw new IOException(I18n.T("Logic.NewDirectory"));
        using var audio=new CallAudio(dir);
        var panel=new Desktop(audio);
        var cameras=new Dictionary<IntPtr,Camera>();
        string? showing=null;
        try{
            await panel.Connect(example,true);
            var desk=panel.Desk!;
            var core=panel.Core!;
            panel.Show();
            var panelHandle=new WindowInteropHelper(panel).Handle;
            Native.SetWindowPos(panelHandle,IntPtr.Zero,1426,30,553,1080,16|64);
            async Task View()
            {
                var hwnd=desk.ViewHandle;
                if(hwnd==IntPtr.Zero||showing==desk.Kind)return;
                showing=desk.Kind;
                if(!cameras.ContainsKey(hwnd)){
                    var device=new Camera(dir,hwnd,desk.Kind,audio);
                    cameras.Add(hwnd,device);
                    await device.Start();
                }
                audio.Log("source",showing);
            }
            var p=new Camera(dir,panelHandle,"duet",audio);
            cameras.Add(panelHandle,p);await p.Start();
            await View();audio.Start();
            panel.BeginListening();
            await Task.Delay(500);
            async Task WaitUntil(Func<bool> ok,int max=15000){
                var limit=audio.Milliseconds+max;
                do{
                    await Task.Delay(45);
                    await View();
                    if(audio.Milliseconds>limit)throw new TimeoutException(I18n.T("Logic.Timeout",core.State.Status,panel.LastHeard,core.State.ListeningHold));
                }while(!ok());
            }
            async Task Speak(int index){
                int previous=panel.Recognized;
                audio.Play(index);
                await WaitUntil(()=>panel.Recognized>previous,8100);
                await Task.Delay(210);
            }
            async Task Settle(){
                await WaitUntil(()=>!core.State.Thinking&&(!core.State.Running||core.State.Paused)&&!audio.Speaking,90000);
                await Task.Delay(420);await View();
                audio.Log("state",$"{desk.Kind} / {core.State.Status} / {core.State.Completed}");
            }
            await Speak(0);await Settle();
            if(desk.Kind!="excel")throw new InvalidOperationException(I18n.T("Logic.SheetNotOpen"));
            await Speak(1);
            await WaitUntil(()=>core.State.Running && core.State.Completed>=2);
            await Task.Delay(125);
            await Speak(2);
            if(!core.State.Paused)throw new InvalidOperationException(I18n.T("Logic.NotPaused"));
            int count=core.State.Completed;
            await Settle();
            await Speak(3);await Settle();
            if(!core.State.Paused||core.State.Completed!=count)throw new InvalidOperationException(I18n.T("Logic.UnexpectedWrite"));
            await Speak(4);await Settle();
            var table=core.State.Scene.Items;
            string mayProfit=I18n.IsEnglish ? "700000" : "70";
            if(table.First(x=>x.Name=="D7").Text!=mayProfit||table.First(x=>x.Name=="D4").Text!="")throw new InvalidOperationException(I18n.T("Logic.WrongResults"));
            await Speak(5);await Settle();
            if(desk.Kind!="ppt"||!core.State.Scene.Items.Any(x=>x.Text?.Contains("12.5")==true))throw new InvalidOperationException(I18n.T("Logic.IncompleteDeck"));
            await Speak(6);await Settle();
            if(core.State.Scene.Items.First(x=>x.Name==I18n.T("Logic.GrowthShape")).Size<=72)throw new InvalidOperationException(I18n.T("Logic.UnchangedSize"));
            await Task.Delay(1700);
            audio.Log("end","verified");
            audio.End();
            foreach(var doc in desk.OpenDocuments)
                await doc.Save(Path.Combine(dir,doc.Kind=="ppt"?I18n.T("Logic.RecordedBrief"):I18n.T("Logic.RecordedWorkbook")),default);
        }
        finally{
            audio.End();
            foreach(var device in cameras.Values)device.Dispose();
            panel.Close();
        }
    }
}
