using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BackgroundAutomation;

namespace Duet;

internal static partial class Verification
{
    sealed class LatePlanner : IBrains
    {
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Intent> Converse(string prompt,string? image,CancellationToken token,Action<string>? partial = null,string? linked = null)
            => Task.FromResult(new Intent("talk","我在这里。",""));
        public async Task<Plan> PlanNext(string prompt,string? image,CancellationToken token,string? linked = null)
        {
            if (prompt.Contains("office-sequence",StringComparison.Ordinal))
                return new("分步修改标题和副标题",[new("text",1,"季度回顾"),new("wait",X:950),
                    new("color",1,"#305690"),new("wait",X:1150),new("text",2,"第二季度")],true);
            Started.TrySetResult();
            // Deliberately ignore cancellation to simulate a late model response.
            await Release.Task;
            return new("过期计划",[new("text",1,"不应写入")],true);
        }
        public void Dispose() => Release.TrySetResult();
    }
    static async Task Until(Func<bool> condition)
    {
        var start = Stopwatch.StartNew();
        while (!condition())
        {
            if (start.ElapsedMilliseconds > 5000) throw new TimeoutException("运行时状态等待超时。");
            await Task.Delay(15);
        }
    }
    static void Screenshot(Panel panel,string file)
    {
        panel.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)panel.ActualWidth*2,(int)panel.ActualHeight*2,192,192,PixelFormats.Pbgra32);
        bmp.Render(panel);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var output = File.Create(file);
        encoder.Save(output);
    }
    private static partial async Task VerifySession(string mode,string path,Workspace deck,Action<object> record)
    {
        if (mode == "--verify-ui")
        {
            var panel = new Panel { Testing = true, ShowInTaskbar = false, ShowActivated = false, Left = -25000, Top = -25000, Topmost = false };
            panel.Show();
            await panel.Ready.WaitAsync(TimeSpan.FromSeconds(50));
            await Task.Delay(350);
            Screenshot(panel,Path.ChangeExtension(path,".png"));
            await panel.Current.Submit("标题改成季度回顾");
            await panel.Current.Submit("副标题改成产品进展与下一步计划");
            await panel.Current.Submit("标题改成蓝色");
            await Task.Delay(160);
            Screenshot(panel,Path.ChangeExtension(path,"office.png"));
            await panel.Current.Submit("标题改成远山");
            Require(panel.Current.State.Scene.Find(1).Text == "远山","界面改口");
            panel.Close();
            record(new { stage = "panel-verified" });
            return;
        }
        if (mode == "--verify-voice")
        {
            using var wave = new MemoryStream();
            using var tts = Voice.Synth();
            tts.SetOutputToWaveStream(wave);
            tts.Speak(I18n.IsEnglish ? "Hold on a second." : "暂停");
            tts.SetOutputToNull();
            wave.Position = 0;
            using var recognizer = Voice.CreateRecognizer(false);
            recognizer.SetInputToWaveStream(wave);
            var heard = recognizer.Recognize(TimeSpan.FromSeconds(4));
            record(new { stage = "voice", engine = recognizer.RecognizerInfo.Culture.Name, tts.Voice.Name,
                heard = heard?.Text, confidence = heard?.Confidence });
            Require(heard != null && Commands.Control(heard.Text) == "pause","语音文件识别");
            using var dictation = Voice.CreateRecognizer(true);
            record(new { stage = "speech-verified", grammars = dictation.Grammars.Count });
            return;
        }
        if (mode == "--verify-live")
        {
            using var live = new Duplex(deck,await deck.Observe(default));
            var replies = new ConcurrentQueue<string>();
            live.Message += (role,msg) => replies.Enqueue(role + " " + msg);
            var liveTimer = Stopwatch.StartNew();
            var edit = live.Submit("把当前 PowerPoint 的标题改为「季度回顾」，副标题改成「产品进展」，请只修改这两段文字。");
            var chat = live.Submit("请问三加四等于几？只回答数字。");
            await Task.WhenAll(edit,chat);
            var current = await deck.Observe(default);
            record(new { stage="duplex-live", ms=liveTimer.ElapsedMilliseconds, replies, current.Items });
            Require(current.Find(1).Text == "季度回顾" && current.Find(2).Text == "产品进展" &&
                replies.Any(r => r.Contains("前台") && r.Contains('7')),"双工实测");
            return;
        }

        using var powerPoint = Process.GetProcessesByName("POWERPNT").First();
        uint pid = (uint)powerPoint.Id;
        using var monitor = new FocusEventMonitor { TargetProcess = pid };
        var observation = new OperationObservation((int)pid,deck.Window);
        var fake = new LatePlanner();
        using var runtime = new Duplex(deck,await deck.Observe(default),fake) { Pace = 0 };
        var messages = new ConcurrentQueue<string>();
        runtime.Message += (role,msg) => messages.Enqueue(role+" "+msg);
        var delayed = runtime.Submit("把画面换一个样式");
        await fake.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await runtime.Submit("为什么天空是蓝色？");
        Require(runtime.State.Running && messages.Contains("前台 我在这里。"),"后台等待期间可进行对话");
        await runtime.Submit("标题改成远山");
        fake.Release.TrySetResult();
        await delayed.WaitAsync(TimeSpan.FromSeconds(4));
        Require((await deck.Observe(default)).Find(1).Text == "远山","拒绝过期回复");
        observation.Sample();
        record(new { stage="late-plan-rejected", version=runtime.State.Version });

        var script = runtime.Submit("把标题和副标题分步修改 office-sequence");
        await Until(() => runtime.State.Completed == 1);
        var timer = Stopwatch.StartNew();
        runtime.SpeechStart();
        double holdMs = timer.Elapsed.TotalMilliseconds;
        await Task.Delay(1250);
        Require(runtime.State.Completed == 1 && runtime.State.ListeningHold,"插话冻结下一次提交");
        await runtime.Submit("暂停",true);
        Require(runtime.State.Paused,"语音暂停");
        await runtime.Submit("进度");
        Require(runtime.State.Paused,"询问状态不恢复手动暂停");
        await runtime.Submit("继续");
        await Until(() => runtime.State.Completed == 2);
        timer.Restart();
        runtime.Stop();
        double stopMs = timer.Elapsed.TotalMilliseconds;
        await script.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(200);
        Require(runtime.State.Completed == 2 && !runtime.State.Running,"停止后没有额外提交");
        record(new { stage="barge-in-pause-resume-stop",holdMs,stopMs, runtime.State.Completed });

        var before = await deck.Observe(default);
        await runtime.Submit("副标题改成用户接管");
        Require(runtime.State.Scene.Find(2).Text == "用户接管","中断后可提交新任务");
        bool stale = false;
        try { await deck.Apply(new("text",1,"过期"),before,default); }
        catch (InvalidOperationException) { stale = true; }
        Require(stale,"拒绝过期画面");
        var result = observation.Complete("",runtime.State.Completed);
        Require(monitor.TargetForegroundEvents == 0 && monitor.TargetFocusEvents == 0,"没有前台激活或焦点事件");
        await runtime.Submit("新增一页：里程碑\n本月验证结果");
        Require(runtime.State.Scene.Pages == 2 && runtime.State.Scene.Page == 2 && runtime.State.Scene.Find(2).Text == "本月验证结果",
            "新页 · " + runtime.State.Status);
        await runtime.Submit("撤销");
        Require(runtime.State.Scene.Pages == 1,"撤销新增幻灯片");
        record(new { stage="office-input-verified",monitor.TargetFocusEvents,monitor.TargetForegroundEvents,
            result.ForegroundUnchanged,result.KeyboardFocusUnchanged,result.CursorUnchanged,stale });
        using var keys = new EmergencyStop(() => { });
        keys.Dispose();
        Require(!keys.Edge(true,2000) && !keys.Edge(true,2020) && !keys.Edge(false,2080) &&
            keys.Edge(true,2220),"双击 Esc");
        record(new { stage="runtime-verified" });
    }
}
