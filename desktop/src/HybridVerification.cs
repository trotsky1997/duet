using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using BackgroundAutomation;

namespace Duet;

internal static partial class Verification
{
    // Deterministic planner, real capture, window message delivery and PowerPoint worker.
    sealed class RoundTrip : IBrains
    {
        public int Round;
        public string? Original;
        public TaskCompletionSource SawWindow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Plan> Delayed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Intent> Converse(string prompt,string? image,CancellationToken token,
            Action<string>? partial = null,string? linked = null)
        {
            Require(image != null && linked != null && image != linked,"前台收到两张图");
            return Task.FromResult(new Intent("talk","仍在核对窗口。",""));
        }
        public Task<Plan> PlanNext(string prompt,string? image,CancellationToken token,string? linked = null)
        {
            using var doc = JsonDocument.Parse(prompt);
            var root = doc.RootElement;
            var slide = root.GetProperty("current");
            var window = root.GetProperty("linkedWindow");
            Require(!string.IsNullOrEmpty(image) && !string.IsNullOrEmpty(linked) && image != linked &&
                root.GetProperty("linkedImage").GetBoolean(),"后台收到两张图");
            if (prompt.Contains("changed-source",StringComparison.Ordinal))
            {
                SawWindow.TrySetResult();
                return Delayed.Task.WaitAsync(token);
            }
            int n = ++Round;
            if (n == 1)
            {
                Original = linked;
                var title = slide.GetProperty("items")[0];
                int x = (int)(title.GetProperty("x").GetDouble()+title.GetProperty("w").GetDouble()/2);
                int y = (int)(title.GetProperty("y").GetDouble()+title.GetProperty("h").GetDouble()/2);
                return Task.FromResult(new Plan("定位标题并改字号",[new("select",X:x,Y:y),new("size",X:42)],false));
            }
            Require(slide.GetProperty("selected").GetInt32() == 1 && slide.GetProperty("items")[0]
                .GetProperty("size").GetInt32() == 42,"后续轮次看到已核验的属性");
            if (n == 2)
                return Task.FromResult(new Plan("点击所在窗口",[new("click",X:window.GetProperty("width").GetInt32()/2,
                    Y:window.GetProperty("height").GetInt32()/2)],false));
            Require(n == 3 && linked != Original && root.GetProperty("confirmed").GetArrayLength() == 2,"手势后刷新并核对");
            return Task.FromResult(new Plan("继续操作原对象",[new("color",Value:"#325EC2")],true));
        }
        public void Dispose() { }
    }

    static async Task Hybrid(string mode,string path,Workspace deck,Scene initial,Action<object> record)
    {
        // Only our own off-screen, non-activating test HWND receives messages. Both
        // images shown by the fixture are exports from a temporary PowerPoint slide.
        string code = "Q" + Random.Shared.Next(10000,99999);
        var source = (await deck.Apply(new("text",1,code),initial,default)).State;
        string nextCode = "R" + Random.Shared.Next(10000,99999);
        var changed = (await deck.Apply(new("text",1,nextCode),source,default)).State;
        var dest = (await deck.Apply(new("text",1,"季度回顾"),changed,default)).State;
        var picture = new Image { Source = Panel.Decode(source.Png), Stretch = Stretch.Uniform };
        var fixture = new Window { Content = picture, ShowActivated = false, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Width = 640, Height = 360,
            Left = -18000, Top = -18000, Background = Brushes.White, Title = "Duet capture test" };
        var monitor = new FocusEventMonitor { TargetProcess = (uint)Environment.ProcessId };
        int clicks = 0;
        try
        {
            fixture.SourceInitialized += (_,_) =>
                HwndSource.FromHwnd(new WindowInteropHelper(fixture).Handle)!.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            fixture.Show();
            var hwnd = new WindowInteropHelper(fixture).Handle;
            HwndSource.FromHwnd(hwnd)!.AddHook((IntPtr w,int msg,IntPtr wp,IntPtr lp,ref bool handled) =>
            {
                if (msg == 0x202)
                {
                    clicks++;
                    picture.Source = Panel.Decode(changed.Png);
                    handled = true;
                }
                return IntPtr.Zero;
            });
            await Task.Delay(250);
            var choice = new WindowChoice(hwnd,(uint)Environment.ProcessId,fixture.Title);
            using var capture = new WindowTarget(choice);
            var first = await capture.Observe(default);
            Require(!first.Stale && first.Png.Length > 100,"关联窗口 WGC 首帧");
            File.WriteAllBytes(Path.ChangeExtension(path,"window.png"),Convert.FromBase64String(first.Png));
            record(new {stage="captured",first.Width,first.Height,first.Stale,bytes=first.Png.Length});
            if (mode == "--verify-hybrid-ui")
            {
                var panel = new Panel { Testing = true, ShowInTaskbar = false, ShowActivated = false, Left = -25000, Top = -25000, Topmost = false };
                panel.Show();
                try
                {
                    await panel.Ready.WaitAsync(TimeSpan.FromSeconds(50));
                    await panel.Current.Submit("标题改成季度回顾");
                    await panel.Current.Link(capture);
                    panel.MakeChips();
                    var action = panel.Current.Submit("点击 480 270");
                    await Until(() => panel.Current.State.Approval != null);
                    await Task.Delay(200);
                    Screenshot(panel,Path.ChangeExtension(path,".png"));
                    panel.Current.Stop();
                    await action;
                    Require(clicks == 0,"界面取消确认");
                    record(new {stage="linked-panel"});
                }
                finally { panel.Close(); }
                return;
            }
            var planner = new RoundTrip();
            using var session = new Duplex(deck,dest,mode is "--verify-hybrid-live" or "--verify-hybrid-flow" ? null : planner) { Pace = 0 };
            await session.Link(capture);
            if (mode == "--verify-hybrid-flow")
            {
                var timer = Stopwatch.StartNew();
                var notes = new System.Collections.Concurrent.ConcurrentQueue<string>();
                session.Message += (_,msg) => notes.Enqueue(msg);
                var work = session.Submit("请先把当前幻灯片的标题字号改成42磅。接着单击关联窗口的正中心一次，" +
                    "核对后观察新出现的以 R 开头的编号，将这个新编号原样写入当前页副标题。保持其他内容不变。");
                bool sent = false, reviewed = false;
                while (!work.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(125))
                {
                    var view = session.State;
                    if (view.Approval != null && !view.Review && !sent)
                    {
                        // Test-only approval is restricted to one click in our own fixture.
                        Require(view.Scene.Find(1).Size == 42 && view.Linked?.Handle == hwnd.ToInt64() &&
                            view.Pointer is { Kind:"click" } a && Math.Abs(a.X-first.Width/2) < 80 &&
                            Math.Abs(a.Y-first.Height/2) < 80 && clicks == 0,"仅允许单击离屏测试窗口中心");
                        sent = true;
                        session.Confirm();
                    }
                    if (view.Review && !reviewed && sent && clicks == 1 && view.Linked?.Stamp != first.Stamp)
                    {
                        reviewed = true;
                        session.Confirm();
                    }
                    await Task.Delay(40);
                }
                if (!work.IsCompleted) session.Stop();
                await work;
                var result = await deck.Observe(default);
                record(new {stage="live-roundtrip",ms=timer.ElapsedMilliseconds,clicks,sent,reviewed,
                    expected=nextCode,actual=result.Find(2).Text,notes,monitor.TargetForegroundEvents,monitor.TargetFocusEvents});
                Require(reviewed && clicks == 1 && result.Find(1).Size == 42 && result.Find(2).Text == nextCode &&
                    monitor.TargetForegroundEvents == 0 && monitor.TargetFocusEvents == 0,"真实双图模型跨窗口分步操作");
                return;
            }
            if (mode == "--verify-hybrid-live")
            {
                var timer = Stopwatch.StartNew();
                await session.Submit("把关联窗口画面中央以 Q 开头的编号原样写入当前幻灯片的副标题，只写编号，其他内容不变。不要操作窗口。")
                    .WaitAsync(TimeSpan.FromSeconds(80));
                var after = await deck.Observe(default);
                record(new {stage="two-image-live",ms=timer.ElapsedMilliseconds,expected=code,actual=after.Find(2).Text,session.State.Status});
                Require(after.Find(2).Text == code && after.Find(1).Text == "季度回顾" && clicks == 0,"真实双图模型提取并回写");
                return;
            }
            var aborted = session.Submit("点击 90 80");
            await Until(() => session.State.Approval != null);
            session.Stop();
            session.Confirm();
            await aborted;
            Require(!session.State.Running && session.State.Approval == null && clicks == 0,"撤销待确认动作");
            var oldPlan = session.Submit("把窗口编号写入副标题 changed-source");
            await planner.SawWindow.Task.WaitAsync(TimeSpan.FromSeconds(5));
            picture.Source = Panel.Decode(changed.Png);
            await Until(() => session.State.Linked?.Stamp != first.Stamp);
            planner.Delayed.TrySetResult(new Plan("旧帧",[new("text",2,code)],true));
            await oldPlan;
            Require(session.Edits == 0 && (await deck.Observe(default)).Find(2).Text == "" &&
                session.State.Status == I18n.T("Core.LinkChanged"),"跨窗口拒绝过时的内容");
            picture.Source = Panel.Decode(source.Png);
            await Until(() => session.State.Linked?.Stamp == first.Stamp);
            var stale = session.Submit("点击 90 80");
            await Until(() => session.State.Approval != null);
            picture.Source = Panel.Decode(dest.Png);
            await Until(() => session.State.Linked?.Stamp != first.Stamp);
            session.Confirm();
            await stale;
            Require(clicks == 0 && !session.State.Running && session.State.Completed == 0,"旧的窗口画面无法授权点击");
            picture.Source = Panel.Decode(source.Png);
            await Until(() => session.State.Linked?.Stamp == first.Stamp);
            record(new {stage="rejected-stale-and-cancelled",clicks,session.Edits});
            var flow = session.Submit("把标题放大，然后点击关联窗口，核对后把刚才的标题改成蓝色");
            await Until(() => session.State.Approval != null || !session.State.Running);
            Require(session.State is { ShowingWindow:true, Approval:not null, Review:false, Completed:1 } &&
                clicks == 0 && planner.Round == 2,"点击前确认 · " + session.State.Status);
            await session.Submit("请问现在在做什么？");
            session.Pause();
            session.Confirm();
            await Task.Delay(130);
            Require(session.State.Paused && clicks == 0 && session.State.Approval != null,"暂停拦截按钮确认");
            session.Resume();
            session.Confirm();
            await Until(() => session.State.Review || !session.State.Running);
            Require(session.State.Review && clicks == 1 && planner.Round == 2,"单次手势待核对 · " + session.State.Status);
            await Until(() => session.State.Linked?.Stamp != first.Stamp);
            session.Confirm();
            await flow.WaitAsync(TimeSpan.FromSeconds(10));
            var final = await deck.Observe(default);
            Require(final.Find(1).Color == "#325EC2" && final.Find(1).Size == 42 && clicks == 1 &&
                session.State.Completed == 3 && session.Edits == 2 && !session.State.ShowingWindow,"COM → CU → COM · " + session.State.Status);
            Require(monitor.TargetForegroundEvents == 0 && monitor.TargetFocusEvents == 0,"测试窗口未抢占焦点");
            record(new {stage="com-cu-com",clicks,planner.Round,session.State.Completed,session.Edits,
                monitor.TargetForegroundEvents,monitor.TargetFocusEvents});
            await session.Link(null);
            session.AllowModel = false;
            var timerLocal = Stopwatch.StartNew();
            await session.Submit("刚才那个标题再大一点");
            double ms = timerLocal.Elapsed.TotalMilliseconds;
            var updated = session.State.Scene;
            Require(updated.Find(1).Size == 48 && updated.Find(2).Size == dest.Find(2).Size &&
                session.State.Linked == null,"解除关联后保留对象引用 · " + session.State.Status);
            var reference = session.State.Selection!;
            var swapped = updated with { Items = [updated.Find(2) with { Id=1 },updated.Find(1) with { Id=2 }] };
            Require(reference.Resolve(swapped)?.Id == 2 &&
                reference.Resolve(updated with { SlideId = updated.SlideId+1 }) == null &&
                reference.Resolve(updated with { Items = [updated.Find(2) with { Id=1 }] }) == null,"对象顺序、删除和跨页");
            Require(session.SelectPreview(updated,updated.Find(2)),"点选副标题");
            await session.Submit("这个改成蓝色");
            await session.Submit("再大一点");
            Require(session.State.Scene.Find(2).Color == "#325EC2" && session.State.Scene.Find(2).Size == 28,"本地连续指代");
            await session.Submit("新增一页：检查指代");
            var edits = session.Edits;
            await session.Submit("刚才那个标题再大一点");
            Require(session.Edits == edits && session.State.Selection == null && session.State.Scene.Pages == 2,"不跨页误改");
            record(new {stage="reference-verified",ms,before=42,after=updated.Find(1).Size,reference});
        }
        finally { fixture.Close(); monitor.Dispose(); }
    }
}
