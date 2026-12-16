using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BackgroundAutomation;

namespace Duet;

internal record View(int Version, bool Running, bool Paused, bool ListeningHold, bool Thinking,
    string Goal, string Status, int Completed, string? Approval, Scene Scene, Act? Pointer,
    ObjectRef? Selection, Scene? Linked, string? LinkedTitle, bool ShowingWindow, bool Review,string? ApprovalId);

// Only this controller can issue a write. Slow model and Office calls always run outside the state lock.
internal sealed class Duplex : IDisposable
{
    readonly object sync = new();
    IBrains brains;
    readonly SemaphoreSlim writer = new(1);
    readonly CancellationTokenSource lifetime = new();
    CancellationTokenSource? work, conversation, gesture;
    TaskCompletionSource<bool>? greenLight;
    TaskCompletionSource<bool>? confirmation;
    bool running, paused, speech, thinking, closed;
    int version, turn, completed;
    string goal = "", status = "Ready";
    string? approval;
    string? approvalId;
    Scene scene;
    ITarget? linked;
    Scene? linkedScene;
    ObjectRef? selection;
    bool showingWindow, review;
    Act? pointer;
    long lastMark;
    bool acting;
    long edits;
    public long Edits { get { lock (sync) return edits; } }
    public bool Committing { get { lock (sync) return acting; } }
    public ITarget Target { get; }
    public bool AllowModel { get; set; } = true;
    public bool ShareImage { get; set; } = true;
    public int Pace { get; set; } = 350;
    public Func<string?>? ReferenceImage { get; set; }
    public event Action<string,string>? Message;
    public event Action<string>? PartialReply;
    public View State
    {
        get
        {
            lock (sync) return new(version,running,paused,speech,thinking,goal,status,completed,approval,scene,
                pointer?.Kind is "point" or "windowPoint" || approval != null || Environment.TickCount64 - lastMark < 1400 ? pointer : null,
                selection,linkedScene,linked?.Title,showingWindow,review,approval==null ? null : approvalId);
        }
    }

    public Duplex(ITarget target, Scene start, IBrains? models = null)
    {
        Target = target;
        scene = start;
        brains = models ?? new Brains();
        _ = Task.Run(ObserveLoop);
    }
    public void HidePointer() { lock (sync) if (approval == null) pointer = null; }

    public bool SelectPreview(Scene frame,Element item)
    {
        lock (sync)
        {
            if (closed || running || thinking || acting || scene.Stale || frame.Stamp != scene.Stamp ||
                !item.Visible || frame.SlideId == 0 || item.ShapeId == 0) return false;
            selection = ObjectRef.For(frame,item);
            pointer = null;
            status = $"已选中对象 {item.Id}";
            return true;
        }
    }

    void UpdateSlide(Scene next)
    {
        scene = next;
        if (!next.Stale && selection?.Resolve(next) == null) selection = null;
    }

    public void ShowWindow(bool show)
    {
        lock (sync)
        {
            if (approval != null || linked == null) return;
            showingWindow = show;
            pointer = null;
        }
    }

    public async Task AddSource(string source)
    {
        if (Target is not OfficeDesk desk) throw new InvalidOperationException("当前是独立窗口任务。");
        var token=lifetime.Token;
        await writer.WaitAsync(token);
        try
        {
            lock(sync)
            {
                if (closed || running || thinking || acting) throw new InvalidOperationException("请先停止当前任务。");
                CancelFront();
                Revoke();
                acting=true;
                status="正在连接";
            }
            var frame=await desk.AddSource(source,token);
            lock(sync)
            {
                UpdateSlide(frame);
                selection=null;
                showingWindow=false;
                status="已连接 "+OfficeDesk.AppName(desk.Kind);
                completed=0;
                goal="";
            }
        }
        finally
        {
            lock(sync) acting=false;
            writer.Release();
        }
    }

    // A different visual source starts new model threads. Local slide selection and
    // undo history stay on the document, even when image sharing is switched off.
    void ClearModelContext()
    {
        if (brains is not Brains old) return;
        brains = new Brains();
        _ = Task.Run(old.Dispose);
    }

    public void ConfigureModel(bool enabled,bool images)
    {
        lock (sync)
        {
            Stop();
            AllowModel = enabled;
            ShareImage = images;
            ClearModelContext();
        }
    }

    // Only an explicit choice by the operator can bind an additional window. Keep the
    // same document worker, cancellation domain, history and writer for both surfaces.
    public async Task Link(ITarget? window)
    {
        if (Target.Kind == "window" || (window != null && window.Kind != "window"))
            throw new InvalidOperationException("只能向 Office 或资源管理器关联一个窗口。");
        var frame = window == null ? null : await window.Observe(lifetime.Token);
        if (frame?.Stale == true) throw new InvalidOperationException("窗口画面不可用，请还原窗口后重试。");
        ITarget? previous;
        await writer.WaitAsync(lifetime.Token);
        try
        {
            lock (sync)
            {
                if (closed || running || thinking || acting)
                    throw new InvalidOperationException("请先停止当前任务，再更换关联窗口。");
                CancelFront();
                Revoke();
                previous = linked;
                ClearModelContext();
                linked = window;
                linkedScene = frame;
                showingWindow = window != null;
                status = window == null ? "已解除窗口关联" : "已关联窗口";
                completed = 0;
                goal = "";
            }
        }
        finally { writer.Release(); }
        if (previous != window) previous?.Dispose();
    }

    async Task<Scene?> ReadLinked(CancellationToken token)
    {
        ITarget? current;
        lock (sync) current = linked;
        if (current == null) return null;
        Scene? next;
        try { next = await current.Observe(token); }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            lock (sync)
                next = current == linked && linkedScene != null ? linkedScene with { Stale = true } : null;
        }
        lock (sync)
        {
            if (closed || current != linked) return null;
            linkedScene = next;
            return next;
        }
    }

    async Task ObserveLoop()
    {
        var token = lifetime.Token;
        int poll = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(35,token);
                var view = State;
                if (view.Running && !view.Paused && (!DesktopSession.HasInteractiveDesktop() || Target.UserOwnsInput))
                    Pause("你已接管目标，手动继续可恢复");
                if (view.Linked != null)
                {
                    var frame = await ReadLinked(token);
                    lock (sync)
                    {
                        if (!closed && running && !paused && showingWindow && linked != null && (gesture != null || approval != null) &&
                            (frame?.Stale != false || linked.UserOwnsInput))
                            Pause("关联窗口已被接管或画面不可用");
                    }
                }
                if (Target.Kind != "window" && (Target.Window == IntPtr.Zero || ++poll % 20 != 0)) continue;
                try
                {
                    if (!await writer.WaitAsync(0,token)) continue;
                    try
                    {
                        var current = await Target.Observe(token);
                        lock (sync)
                        {
                            if (!closed && version == view.Version)
                            {
                                if (!acting && running && Target.Kind != "window" && scene.Stamp != current.Stamp)
                                    Pause("目标已被手动修改，请检查后继续");
                                UpdateSlide(current);
                            }
                        }
                    }
                    finally { writer.Release(); }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    lock (sync)
                    {
                        scene = scene with { Stale = true };
                        if (!running) status = ex.Message;
                    }
                    if (State.Running) Pause("画面不可用，请重新选择目标");
                    await Task.Delay(400,token);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public void SpeechStart()
    {
        lock (sync)
        {
            if (closed) return;
            speech = true;
            if (gesture != null) _ = gesture.CancelAsync();
            CancelFront();
        }
    }
    public void SpeechRejected()
    {
        lock (sync)
        {
            if (speech && running) Pause("没有听清，已暂停");
            speech = false;
            Wake();
        }
    }
    void Wake()
    {
        if (paused || speech) return;
        greenLight?.TrySetResult(true);
        greenLight = null;
    }
    void CancelFront()
    {
        ++turn;
        if (thinking) PartialReply?.Invoke("");
        thinking = false;
        if (conversation != null) _ = conversation.CancelAsync();
        conversation = null;
    }

    public void Pause(string reason = "Paused")
    {
        lock (sync)
        {
            CancelFront();
            speech = false;
            if (gesture != null) _ = gesture.CancelAsync();
            if (running) { paused = true; status = reason; }
            else status = "当前没有后台任务";
        }
    }
    public void Resume()
    {
        lock (sync)
        {
            CancelFront();
            speech = false;
            if (!running) { status = "当前没有后台任务"; return; }
            if (Target.UserOwnsInput || !DesktopSession.HasInteractiveDesktop())
            { paused = true; status = "目标正在使用中"; return; }
            paused = false;
            status = approval == null ? "Resuming" : "等待你的确认";
            Wake();
        }
    }

    void Revoke()
    {
        ++version;
        if (gesture != null) _ = gesture.CancelAsync();
        if (work != null) _ = work.CancelAsync();
        work = null;
        confirmation?.TrySetCanceled();
        confirmation = null;
        greenLight?.TrySetCanceled();
        greenLight = null;
        approval = null;
        review = false;
        pointer = null;
        speech = paused = running = false;
    }
    public void Stop()
    {
        lock (sync)
        {
            CancelFront();
            Revoke();
            status = acting ? "已停止，正在核对已提交动作" : "Stopped";
        }
    }
    public void Confirm(string? id=null)
    {
        lock (sync)
        {
            if (id!=null && (confirmation==null || id!=approvalId || paused || speech))
                throw new InvalidOperationException("确认已失效或已暂停。请重新读取任务状态。");
            if (!paused && !speech) confirmation?.TrySetResult(true);
        }
    }

    public Task Submit(string raw, bool spoken = false)
    {
        string input = raw.Trim();
        if (input.Length == 0) { SpeechRejected(); return Task.CompletedTask; }
        Message?.Invoke("你",input);
        lock (sync)
        {
            if (closed) return Task.CompletedTask;
            CancelFront();
            speech = false;
            switch (Commands.Control(input))
            {
                case "stop": Stop(); Message?.Invoke("控制",status); return Task.CompletedTask;
                case "pause": Pause(); Message?.Invoke("控制",status); return Task.CompletedTask;
                case "resume": Resume(); Message?.Invoke("控制",status); return Task.CompletedTask;
                case "status":
                    Wake();
                    Message?.Invoke("前台",$"{status}. {completed} actions verified.");
                    return Task.CompletedTask;
            }
            try
            {
                if(Target is OfficeDesk {Live:true} desk){
                    var quick=Monthly.Resolve(input,desk,scene);
                    if(quick.steps!=null){
                        if(quick.response!=null)Message?.Invoke("助手",quick.response);
                        return Begin(input,quick.steps);
                    }
                }
                var actions = Commands.Parse(input,Target.Kind,scene,selection);
                if (actions != null) return Begin(input,actions);
            }
            catch (Commands.UnclearRole) when (AllowModel && ShareImage && !Commands.IsQuestion(input))
            {
                // A custom slide can have a visual heading without any title placeholder.
                // Resolve it before writing, never retry a submitted COM edit as a click.
                return Begin(input,null);
            }
            catch (Exception e) { paused = running; status = e.Message; Message?.Invoke("控制",status); return Task.CompletedTask; }
            if (!AllowModel)
            {
                if (running && (spoken || !Commands.IsQuestion(input))) Pause("本地未识别，任务已暂停");
                Wake();
                Message?.Invoke("前台","本地命令未匹配。打开「模型协作」后可以自由描述任务。");
                return Task.CompletedTask;
            }
            bool question = Commands.IsQuestion(input);
            if (!question && Commands.IsWork(input)) return Begin(input,null);
            // A clear question never stalls unrelated work. Ambiguous changes hold the next write.
            if (running && !question) speech = true;
            Wake();
            conversation = new CancellationTokenSource();
            var ticket = turn;
            var ct = conversation.Token;
            thinking = true;
            return Task.Run(() => Talk(input,ticket,ct));
        }
    }

    async Task Talk(string input, int ticket, CancellationToken token)
    {
        try
        {
            var snapshot = State;
            var reference = ShareImage ? ReferenceImage?.Invoke() : null;
            var image = ShareImage ? reference ?? (snapshot.Scene.Stale ? null : snapshot.Scene.Png) : null;
            var other = ShareImage && image != null && reference == null && snapshot.Linked is { Stale:false } extra ? extra.Png : null;
            string prompt = JsonSerializer.Serialize(new { user = input, target = Target.Kind, desk = DeskInfo(), snapshot.Goal,
                snapshot.Status, snapshot.Completed, snapshot.Running, current = snapshot.Scene.Describe(snapshot.Selection),
                linkedWindow = snapshot.Linked?.Describe(), referenceOnly = reference != null, linkedImage = other != null }, Wire.Json);
            var reply = await brains.Converse(prompt,image,token, prefix =>
            {
                lock (sync) if (turn == ticket && !closed) PartialReply?.Invoke(prefix);
            },other);
            Task? next = null;
            lock (sync)
            {
                if (turn != ticket || closed || token.IsCancellationRequested) return;
                PartialReply?.Invoke("");
                thinking = false;
                speech = false;
                Message?.Invoke("前台",reply.Reply);
                switch (reply.Mode)
                {
                    case "stop": Stop(); break;
                    case "pause": Pause(); break;
                    case "resume": Resume(); break;
                    case "work" when !string.IsNullOrWhiteSpace(reply.Goal): next = Begin(reply.Goal,null); break;
                    default: Wake(); break;
                }
            }
            if (next != null) await next;
        }
        catch (Exception e)
        {
            lock (sync)
            {
                if (turn != ticket || closed) return;
                PartialReply?.Invoke("");
                thinking = false;
                if (speech && running) Pause("意图未确认，请手动继续");
                speech = false;
                Wake();
                Message?.Invoke("前台",e.Message);
            }
        }
    }

    Task Begin(string text, Act[]? actions)
    {
        string previous = running ? goal : "";
        Revoke();
        goal = text;
        completed = 0;
        status = actions == null ? "Planning" : "Getting ready";
        running = true;
        work = new CancellationTokenSource();
        int ticket = version;
        var ct = work.Token;
        var initial = State;
        return Task.Run(() => Perform(ticket,text,previous,actions,initial,ct));
    }
    void Check(int ticket, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (closed || version != ticket || !running) throw new OperationCanceledException();
    }

    async Task Ready(int ticket, CancellationToken token)
    {
        while (true)
        {
            Task signal;
            lock (sync)
            {
                Check(ticket,token);
                if (!paused && !speech) return;
                greenLight ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                signal = greenLight.Task;
            }
            await signal.WaitAsync(token);
        }
    }

    object? DeskInfo() => Target is OfficeDesk desk ? new { desk.HasFolder, opened=desk.OpenNames } : null;

    async Task Approve(Act action,int ticket,CancellationToken token,string? checkResult = null,string? filePrompt = null)
    {
        Task decision;
        lock (sync)
        {
            Check(ticket,token);
            review = checkResult != null;
            showingWindow = linked != null && filePrompt == null;
            status = review ? "请核对窗口结果" : "等待你的确认";
            approval = filePrompt ?? checkResult ?? action.Label;
            approvalId=Guid.NewGuid().ToString("N");
            pointer = review || filePrompt!=null ? null : action;
            confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            decision = confirmation.Task;
        }
        await decision.WaitAsync(token);
        lock (sync) { Check(ticket,token); confirmation = null; approval = null; review = false; }
    }

    async Task<Scene> ReadScene(int ticket,CancellationToken token)
    {
        await writer.WaitAsync(token);
        try
        {
            var current = await Target.Observe(token);
            lock (sync) { Check(ticket,token); UpdateSlide(current); }
            return current;
        }
        finally { writer.Release(); }
    }

    async Task Perform(int ticket,string text,string previous,Act[]? direct,View initial,CancellationToken token)
    {
        try
        {
            await Ready(ticket,token);
            // The isolated presentation is only written by this session. A direct command
            // can reuse the last render. The COM worker still re-reads and compares the
            // live objects before every mutation, then exports the verified result.
            bool usePreview = direct != null && Target.Kind != "window" && Target.Window == IntPtr.Zero &&
                !initial.Scene.Stale;
            var current = usePreview ? initial.Scene : await ReadScene(ticket,token);
            if (direct != null && current.Stamp != initial.Scene.Stamp)
                throw new InvalidOperationException("画面已变化，请重新定位。");
            var receipts = new List<string>();
            for (int round=0; round < 6; round++)
            {
                await Ready(ticket,token);
                var extra = direct != null ? initial.Linked : await ReadLinked(token);
                Plan plan;
                if (direct == null)
                {
                    if (!AllowModel) throw new InvalidOperationException("模型协作已关闭。");
                    if (current.Stale) throw new InvalidOperationException("当前画面已过期。");
                    string? second = ShareImage && extra is { Stale:false } ? extra.Png : null;
                    var prompt = JsonSerializer.Serialize(new { target = Target.Kind, user = text, desk = DeskInfo(),
                        replaces = previous, confirmed = receipts, current = current.Describe(State.Selection),
                        linkedWindow = extra?.Describe(), linkedImage = second != null },Wire.Json);
                    plan = await brains.PlanNext(prompt,ShareImage ? current.Png : null,token,second);
                    if (plan.Actions == null || plan.Actions.Length > 6) throw new InvalidOperationException("单批动作超限。");
                }
                else plan = new("",direct,true);
                lock (sync)
                {
                    Check(ticket,token);
                    if (plan.Note.Length > 0) Message?.Invoke("后台",plan.Note);
                }
                if (plan.Actions.Length == 0 && !plan.Done)
                    throw new InvalidOperationException("需要更多信息，已停止自动重试。");
                if (Target.Kind == "window" && plan.Actions.Length > 1)
                    throw new InvalidOperationException("外部窗口请逐步确认。");
                int windowStep = Array.FindIndex(plan.Actions,a => a.UsesWindow);
                if (windowStep >= 0 && plan.Actions.Length > 1)
                {
                    if (extra == null || extra.Stale) throw new InvalidOperationException("需要可用的关联窗口。");
                    // Never execute later coordinates or edits from a pre-gesture plan.
                    // Execute the first surface only, then ask again with fresh evidence.
                    plan = plan with { Actions = plan.Actions[..Math.Max(1,windowStep)], Done = false };
                }
                int transition=Array.FindIndex(plan.Actions,a=>a.ChangesView || a.TransfersFile);
                if (direct==null && transition>=0 && transition+1 < plan.Actions.Length)
                    plan=plan with { Actions=plan.Actions[..(transition+1)], Done=false };
                foreach (var step in plan.Actions)
                {
                    await Ready(ticket,token);
                    bool companion = Target.Kind != "window" && step.UsesWindow;
                    ITarget destination;
                    lock (sync)
                    {
                        Check(ticket,token);
                        destination = companion ? linked ?? throw new InvalidOperationException("请先关联要操作的窗口。") : Target;
                    }
                    var before = companion ? extra ?? throw new InvalidOperationException("关联窗口没有可用画面。") : current;
                    var action = step;
                    if (action.Kind == "select" && action.Id == 0)
                    {
                        if (action.X < 0 || action.Y < 0 || action.X >= current.Width || action.Y >= current.Height ||
                            current.Hit(action.X,action.Y) is not { } hit)
                            throw new InvalidOperationException("这个位置没有可选的可见对象。");
                        action = step with { Id = hit.Id };
                    }
                    if ((action.EditsObject || action.TransfersFile || action.Kind is "open" or "details") && action.Id == 0)
                        action = step with { Id = State.Selection?.Resolve(current)?.Id ??
                            throw new InvalidOperationException("请先选中本页的对象。") };
                    action.Check(before,destination.Kind);
                    if (action.Kind == "wait") { await Task.Delay(action.X,token); continue; }
                    if (action.Kind is "point" or "select" or "inspect" or "windowPoint")
                    {
                        lock (sync)
                        {
                            Check(ticket,token);
                            if ((companion ? linkedScene : scene)?.Stamp != before.Stamp)
                                throw new InvalidOperationException("预览已变化，请重新选择。");
                            if (action.Kind is "select" or "inspect")
                                selection = ObjectRef.For(current,current.Find(action.Id));
                            if (action.Kind=="inspect")
                            {
                                var item=before.Find(action.Id);
                                string detail=item.Name+" · "+(item.Text is "" or null ? "空白" : item.Text)+
                                    (item.Formula==null ? "" : " · "+item.Formula);
                                Message?.Invoke("回读",detail[..Math.Min(4000,detail.Length)]);
                                receipts.Add(detail[..Math.Min(500,detail.Length)]);
                                completed++;
                            }
                            pointer = action;
                            lastMark = Environment.TickCount64;
                            showingWindow = companion;
                            status = action.Kind is "select" or "inspect" ? "已选中 "+before.Find(action.Id).Name : "已在预览中标记";
                        }
                        continue;
                    }
                    if (destination.Kind == "window")
                    {
                        if (direct == null && !ShareImage)
                            throw new InvalidOperationException("已关闭画面共享，窗口操作请使用本地坐标指令。");
                        await Approve(action,ticket,token);
                    }
                    if (action.TransfersFile || (action.Kind=="open" && direct==null))
                    {
                        var entry=before.Find(action.Id);
                        var request=action.TransfersFile ? $"将「{entry.Name}」{action.Label}" :
                            $"打开「{entry.Name}」{(entry.Role=="文件" ? "的工作副本" : "")}，后续模型可以读取其中内容";
                        await Approve(action,ticket,token,filePrompt:request);
                    }
                    if (receipts.Count >= 24) throw new InvalidOperationException("已达单次任务动作上限。");
                    if (receipts.Count != 0 && Pace > 0) await Task.Delay(Pace,token);
                    var evidence = !companion && direct == null && ShareImage && extra is { Stale:false } &&
                        extra.Handle != Target.Window.ToInt64() ? extra : null;
                    var receipt = await Commit(destination,action,before,evidence,ticket,token);
                    if (!companion) current = receipt.State;
                    if (!receipt.Verified)
                    {
                        if (!companion || plan.Done) { Finish(ticket,receipt.Detail); return; }
                        // A changed screenshot alone does not prove that the gesture succeeded.
                        // Only explicit human verification can unlock the next planning round.
                        await Ready(ticket,token);
                        await Approve(action,ticket,token,receipt.Detail + " 符合预期再继续。");
                        lock (sync) { Check(ticket,token); completed++; }
                        receipts.Add("用户已核对关联窗口操作 · " + action.Label);
                        continue;
                    }
                    receipts.Add(receipt.Detail);
                    if (action.Kind is "details" or "grid" or "formula" or "cell" || action.TransfersFile)
                    {
                        lock (sync) { Check(ticket,token); Message?.Invoke("回读",receipt.Detail); }
                    }
                }
                if (plan.Done)
                {
                    if(direct!=null && Target is OfficeDesk {Live:true}){
                        var answer=Monthly.Result(text,current,plan.Actions.LastOrDefault());
                        if(answer!=null)lock(sync){Check(ticket,token);Message?.Invoke("助手",answer);}
                    }
                    Finish(ticket,receipts.Count > 0 ? $"{receipts.Count} actions verified" :
                        plan.Actions.Length == 0 ? "未执行修改" :
                        plan.Actions[^1].Kind == "select" ? State.Status : "已标记");
                    return;
                }
                current = await ReadScene(ticket,token);
            }
            Finish(ticket,"已到规划上限，请检查进度");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || State.Version != ticket) { }
        catch (Exception e)
        {
            try { await ReadScene(ticket,token); } catch { }
            Finish(ticket,e.Message);
        }
    }

    async Task<Receipt> Commit(ITarget destination,Act action, Scene before,Scene? evidence,int ticket,CancellationToken token)
    {
        bool companion = destination != Target;
        while (true)
        {
            await Ready(ticket,token);
            await writer.WaitAsync(token);
            try
            {
                if (evidence != null) await ReadLinked(token);
                Task<Receipt> pending;
                lock (sync)
                {
                    Check(ticket,token);
                    if (paused || speech) continue;
                    if (!DesktopSession.HasInteractiveDesktop() || Target.UserOwnsInput || destination.UserOwnsInput)
                    { Pause("目标已由你接管，已暂停"); continue; }
                    var live = companion ? linkedScene : scene;
                    if (live == null || live.Stale || live.Stamp != before.Stamp || live.Handle != before.Handle || live.Scope != before.Scope)
                        throw new InvalidOperationException("目标已变化，已放弃旧指令。");
                    if (evidence != null && (linkedScene == null || linkedScene.Stale ||
                        evidence.Handle != linkedScene.Handle || evidence.Stamp != linkedScene.Stamp))
                        throw new InvalidOperationException("关联窗口已变化，已放弃基于旧画面的修改。");
                    showingWindow = companion;
                    status = action.Label;
                    pointer = action;
                    lastMark = Environment.TickCount64;
                    acting = true;
                    if (action.IsGesture || action.Kind == "fill" || action.TransfersFile)
                        gesture = CancellationTokenSource.CreateLinkedTokenSource(token);
                    if (action.ChangesDocument) edits++;
                    // The commit boundary is admission to this single-request worker.
                    pending = destination.Apply(action,before,gesture?.Token ?? token);
                }
                Receipt result;
                try { result = await pending; }
                catch (Exception error)
                {
                    Scene? check = null;
                    try { check = await destination.Observe(lifetime.Token); } catch { }
                    lock (sync)
                    {
                        if (!closed)
                        {
                            var observed = check ?? before with { Stale = true };
                            if (companion) linkedScene = observed;
                            else UpdateSlide(observed);
                        }
                        if (ticket != version && !running)
                            status = check == null ? "已停止，最后一次提交结果未知" : "已停止，请核对最新预览";
                    }
                    if (error is OperationCanceledException && !token.IsCancellationRequested)
                        throw new InvalidOperationException(action.TransfersFile ? "文件操作已中断，请核对目录。" : "手势已中断并尝试释放，请核对预览。");
                    throw;
                }
                lock (sync)
                {
                    if (!closed)
                    {
                        if (companion) linkedScene = result.State;
                        else UpdateSlide(result.State);
                    }
                    if (ticket != version && !running) status = "已停止，已核对最后一次提交";
                    Check(ticket,token);
                    if (result.Verified)
                    {
                        completed++;
                        if (action.EditsObject)
                            selection = ObjectRef.For(result.State,result.State.Find(action.Id));
                        else if (action.Kind=="append" && result.State.Items.LastOrDefault() is { } last)
                            selection = ObjectRef.For(result.State,last);
                        else if (action.Kind=="locate" && result.State.Items.FirstOrDefault(i=>i.Name.Equals(action.Value,StringComparison.OrdinalIgnoreCase)) is { } cell)
                            selection=ObjectRef.For(result.State,cell);
                        else if (action.Kind is "add" or "undo" || action.TransfersFile) selection = null;
                    }
                }
                return result;
            }
            finally
            {
                lock (sync)
                {
                    gesture?.Dispose();
                    gesture = null;
                    acting = false;
                }
                writer.Release();
            }
        }
    }

    void Finish(int ticket,string note)
    {
        lock (sync)
        {
            if (ticket != version || closed) return;
            running = paused = false;
            status = note;
            Message?.Invoke("后台",note);
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (closed) return;
            closed = true;
            Stop();
        }
        lifetime.Cancel();
        brains.Dispose();
        linked?.Dispose();
        Target.Dispose();
    }
}
