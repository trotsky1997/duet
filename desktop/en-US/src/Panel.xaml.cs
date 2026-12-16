using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BackgroundAutomation;
using Microsoft.Win32;

namespace Duet;

internal partial class Panel : Window
{
    readonly Voice voice = new();
    readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly EmergencyStop emergency;
    Duplex? session;
    WindowTarget? reference;
    volatile string? referenceImage;
    string? shown;
    bool compact, changing, disposing, model = true, share = true;
    long generation;
    int pace = 350;
    string? partial;
    TextBlock? streaming;
    public Task Ready => ready.Task;
    public Duplex Current => session ?? throw new InvalidOperationException("还没有选择目标。");
    static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public Panel(string? presentation = null)
    {
        InitializeComponent();
        var area = SystemParameters.WorkArea;
        Height = Math.Min(Height,area.Height - 10);
        Left = area.Right - Width - 12;
        Top = area.Top + (area.Height-Height)/2;
        Loaded += async (_,_) =>
        {
            await Switch(async () => await OfficeDesk.Open(presentation));
            refresh.Start();
            ready.TrySetResult();
        };
        refresh.Tick += (_,_) => PaintState();
        emergency = new EmergencyStop(() =>
        {
            var active = session;
            if (active == null) return;
            active.Stop();
            Dispatcher.BeginInvoke(() => { voice.Hush(); AddLine("控制","已紧急停止。"); });
        });
        voice.Onset += () => session?.SpeechStart();
        voice.Partial += text => partial = text;
        voice.Rejected += () => { partial = null; session?.SpeechRejected(); };
        voice.Heard += text =>
        {
            partial = null;
            var s = session;
            if (s != null && !changing && !disposing) _ = s.Submit(text,true);
        };
        Closing += ClosingWindow;
        Closed += (_,_) =>
        {
            disposing = true;
            emergency.Dispose();
            refresh.Stop();
            voice.Dispose();
            reference?.Dispose();
            session?.Dispose();
            if (!Testing) Application.Current.Shutdown();
        };
    }
    public bool Testing { get; set; }

    void ClosingWindow(object? sender,CancelEventArgs e)
    {
        if (!Testing && !MayDiscard()) e.Cancel = true;
    }
    bool MayDiscard()
    {
        if (session?.Target is not OfficeDesk desk || (!desk.Unsaved && !session.Committing && !session.State.Running)) return true;
        return MessageBox.Show(this,"仍有未保存的工作副本或正在执行的任务。要结束会话并放弃未保存的修改吗？","Duet",MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    async Task Switch(Func<Task<ITarget>> create)
    {
        if (changing || !MayDiscard()) return;
        changing = true;
        session?.Stop();
        ITarget? next = null;
        TargetButton.IsEnabled = Send.IsEnabled = SourceAction.IsEnabled = false;
        Status.Text = "正在连接目标…";
        FileActions.IsEnabled = false;
        Chips.IsEnabled = false;
        try
        {
            next = await create();
            var scene = await next.Observe(default);
            if (disposing) return;
            var prior = session;
            long id = ++generation;
            session = new Duplex(next,scene) { AllowModel = model, ShareImage = share, Pace = pace,
                ReferenceImage = () => referenceImage };
            next = null;
            if (prior != null) _ = Task.Run(prior.Dispose);
            streaming = null;
            session.PartialReply += prefix => Dispatcher.BeginInvoke(() =>
            {
                if (id != generation || disposing) return;
                if (prefix.Length == 0)
                {
                    if (streaming != null) Messages.Children.Remove(streaming);
                    streaming = null;
                    return;
                }
                if (streaming == null)
                {
                    streaming = new TextBlock { Margin = new Thickness(50,4,0,6), FontSize = 13.5,
                        TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
                    Messages.Children.Add(streaming);
                }
                streaming.Text = prefix;
                Scroll.ScrollToEnd();
            });
            session.Message += (role,text) => Dispatcher.BeginInvoke(() =>
            {
                if (id != generation || disposing) return;
                AddLine(role,text);
                if (role == "前台")
                {
                    try { voice.Speak(text); }
                    catch (Exception e) { AddLine("语音",e.Message); }
                }
            });
            shown = null;
            Messages.Children.Clear();
            lastKind=null;
            EmptyTitle.Text = "新建演示文稿";
            EmptyDescription.Text = "输入标题和副标题，或选择已有文件";
            FileActions.Visibility = Visibility.Visible;
            AddLine("Duet",session.Target.Kind switch
            {
                "ppt" when session.Target.Window != IntPtr.Zero => "已连接 PowerPoint 当前文稿。修改会直接显示在原窗口中。你切回 PowerPoint 时，后台会让出控制权。",
                "ppt" when scene.Items.All(i => string.IsNullOrEmpty(i.Text)) => "已连接桌面版 PowerPoint。试试「标题改成季度回顾」，或打开已有文稿的工作副本。",
                "ppt" => "正在编辑 PowerPoint 工作副本。点幻灯片可以选取文字对象，完成后点「另存副本」。",
                "word" => "已连接 Word。试试「第1段改成季度回顾」或「追加一段：项目进展」。",
                "excel" => "已连接 Excel。试试「A1写入42」和「B1公式=A1*2」。",
                "explorer" => "已连接资源管理器。点选文件后点「打开选中」，或输入「筛选 .xlsx」。",
                _ => "当前窗口已接入。点预览选择坐标，或描述要做的操作。每次窗口手势都需要你在这里确认。"
            });
            MakeChips();
        }
        catch (Exception ex)
        {
            AddLine("连接",ex.GetBaseException().Message);
            if (session == null)
            {
                Status.Text = "连接失败";
                EmptyTitle.Text = "目标未连接";
                EmptyDescription.Text = "点左上角选择 Office 文档或本地目录";
                FileActions.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            if (next != null) await Task.Run(next.Dispose);
            changing = false;
            TargetButton.IsEnabled = FileActions.IsEnabled = Chips.IsEnabled = true;
            Send.IsEnabled = SourceAction.IsEnabled = session != null;
            PaintState();
        }
    }

    string? lastKind;
    internal void MakeChips()
    {
        Chips.Children.Clear();
        bool folder=Current.Target is OfficeDesk { HasFolder:true };
        string link=Current.State.Linked!=null ? "更换窗口" : "关联窗口";
        string[] texts = Current.Target.Kind switch
        {
            "explorer" => ["打开选中","上一级","刷新",link],
            "word" or "excel" => [folder ? "返回目录" : "打开文件",link,"读取选中","撤销"],
            "ppt" when folder => ["返回目录",link,"标题放大","撤销"],
            "ppt" when Current.State.Linked != null => ["更换窗口","标题放大","撤销","进度"],
            "ppt" when Current.Target.Window == IntPtr.Zero => ["在 PowerPoint 中查看","关联窗口","撤销","进度"],
            "ppt" => ["关联窗口","标题放大","撤销","进度"],
            _ => ["标记位置","问问画面","进度"]
        };
        foreach (string text in texts)
        {
            var button = new Button { Style = (Style)FindResource("Chip"),Content = text };
            if (text == "在 PowerPoint 中查看") { button.Background = Ink("#FCE6DB"); button.Foreground = Ink("#994322"); }
            button.Click += (_,_) =>
            {
                if (text == "在 PowerPoint 中查看") { ShowNative(); return; }
                if (text == "打开文件") { OpenPpt(); return; }
                if (text is "关联窗口" or "更换窗口") { LinkMenu(button); return; }
                if (text == "标记位置") { AddLine("Duet","在预览上点一下即可定位，指令框中可以把「点击」改为「标记」。"); return; }
                Run(text == "问问画面" ? "画面上现在有什么？" : text);
            };
            Chips.Children.Add(button);
        }
    }

    void AddLine(string role,string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var line = new Grid { Margin = new Thickness(1,4,0,6) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(49) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var label = new TextBlock { Text = role, Foreground = Ink(role switch { "后台" => "#367663",
            "你" => "#767C8A", "控制" => "#AB512C", _ => "#292D39" }), FontSize = 12, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,3,2,0) };
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 22, FontSize = 13.5,
            Foreground = Ink("#3B404A") };
        Grid.SetColumn(body,1);
        line.Children.Add(label);
        line.Children.Add(body);
        Messages.Children.Add(line);
        if (Messages.Children.Count > 60) Messages.Children.RemoveAt(0);
        Scroll.ScrollToEnd();
    }

    internal static BitmapImage Decode(string png)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(png));
        var img = new BitmapImage();
        img.BeginInit();
        img.StreamSource = stream;
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        img.Freeze();
        return img;
    }

    async void RefreshReference(WindowTarget target)
    {
        try
        {
            var scene = await target.Observe(default);
            if (target == reference) referenceImage = scene.Stale ? null : scene.Png;
        }
        catch { if (target == reference) referenceImage = null; }
    }
    string? lastHeader;
    bool? lastMic;
    string? lastMode;
    long nextReference;
    void PaintState()
    {
        if (disposing || session == null || changing) return;
        if (reference != null && Environment.TickCount64 >= nextReference)
        {
            nextReference = Environment.TickCount64+200;
            RefreshReference(reference);
        }
        var s = session.State;
        string kind=session.Target.Kind;
        string tag=kind+(session.Target is OfficeDesk { HasFolder:true } ? "/folder" : "");
        if (lastKind!=tag)
        {
            lastKind=tag;
            SourceAction.Visibility=kind=="window" ? Visibility.Collapsed : Visibility.Visible;
            SourceAction.Content=kind=="explorer" ? "属性" : "另存副本";
            Prev.Visibility=Next.Visibility=kind=="window" ? Visibility.Collapsed : Visibility.Visible;
            SourceIcon.Text=kind switch { "explorer"=>"\uE8B7","excel"=>"\uE80A","word"=>"\uE8A5","ppt"=>"\uE8A1",_=>"\uE737" };
            SourceIcon.Foreground=Ink(kind switch { "excel"=>"#147650","word"=>"#2E60A7","explorer"=>"#A66A12","ppt"=>"#BC4522",_=>"#444956" });
            ShowSlide.Content=kind=="ppt" ? "幻灯片" : OfficeDesk.AppName(kind);
            MakeChips();
        }
        var frame = s.ShowingWindow && s.Linked != null ? s.Linked : s.Scene;
        LinkedBar.Visibility = s.Linked == null ? Visibility.Collapsed : Visibility.Visible;
        if (s.Linked != null)
        {
            LinkedName.Text = "窗口 · " + s.LinkedTitle;
            LinkedName.ToolTip = s.LinkedTitle;
            ShowSlide.Background = s.ShowingWindow ? Brushes.Transparent : Brushes.White;
            ShowLinked.Background = s.ShowingWindow ? Brushes.White : Brushes.Transparent;
            ShowSlide.IsEnabled = s.Approval == null;
            UnlinkButton.IsEnabled = !s.Running && !s.Thinking && !session.Committing;
        }
        if (shown != frame.Png && frame.Png.Length > 0)
        {
            Art.ImageSource = Decode(frame.Png);
            shown = frame.Png;
        }
        string header = s.ListeningHold ? "正在听" : s.Thinking ? "正在思考" : s.Paused ? "已暂停" :
            s.Approval != null ? (s.Review ? "等待核对" : "等待确认") :
            s.Running ? "后台工作中" : voice.Enabled ? "正在聆听" : "就绪";
        if (header != lastHeader)
        {
            lastHeader = header;
            FrontState.Text = header;
            Dot.Fill = Ink(s.Paused ? "#DA8A47" : s.Running || s.Thinking ? "#746CAF" : "#44927C");
        }
        string mode = (model ? (share ? (s.Linked != null ? "Codex · 目标与关联窗口" : "Codex · 目标画面与文字") : "Codex · 仅文字与对象") : "本地命令") +
            (reference != null && share && model ? "  /  参考窗" : "");
        if (mode != lastMode) { Mode.Text = mode; lastMode = mode; }
        if (voice.Enabled != lastMic)
        {
            lastMic = voice.Enabled;
            Mic.Background = voice.Enabled ? Ink("#FCE6DB") : Brushes.Transparent;
            Mic.Foreground = voice.Enabled ? Ink("#A74925") : Ink("#444956");
        }
        if (voice.Enabled) Hint.Text = partial ?? "正在聆听，也可以打字…";
        else Hint.Text = "输入指令，或点麦克风说话";
        bool ppt = session.Target.Kind == "ppt";
        bool blank = ppt && !s.ShowingWindow && frame.Pages == 1 && frame.Items.Length == 2 && frame.Items.All(i => i.Text == "") &&
            session.Target.Title == "新建演示文稿";
        EmptySlide.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
        SourceTitle.Text=kind switch
        {
            "explorer"=>"目录 · "+new DirectoryInfo(session.Target.Title).Name,
            "word" or "excel"=>OfficeDesk.AppName(kind)+" · "+session.Target.Title,
            "ppt"=>blank ? "Microsoft PowerPoint" : (session.Target.Window==IntPtr.Zero ? "副本 · " : "直连 · ")+session.Target.Title,
            _=>session.Target.Title
        };
        PageStatus.Text = s.ShowingWindow ? "关联窗口" : kind=="window" ? "后台" :
            $"第 {frame.Page}/{frame.Pages} "+(kind is "word" or "excel" ? "组" : "页");
        SourceTitle.ToolTip = session.Target.Title;
        SourceAction.IsEnabled = !(s.Running || s.Thinking || session.Committing) && (kind!="explorer" || s.Selection!=null);
        Prev.IsEnabled = s.Scene.Page > 1 && s.Approval == null;
        Next.IsEnabled = s.Scene.Page < s.Scene.Pages && s.Approval == null;
        Status.Text = s.ListeningHold && s.Running ? "等待你的指令" : s.Status;
        Status.ToolTip = s.Status;
        PauseButton.IsEnabled = s.Running;
        PauseButton.Content = s.Paused ? "\uE768" : "\uE769";
        StopButton.IsEnabled = s.Running || s.Thinking || voice.ReadAloud;
        Stale.Visibility = frame.Stale ? Visibility.Visible : Visibility.Collapsed;
        ConfirmBar.Visibility = s.Approval != null ? Visibility.Visible : Visibility.Collapsed;
        Chips.Visibility = s.Approval != null || compact ? Visibility.Collapsed : Visibility.Visible;
        ConfirmText.Text = s.Approval;
        ConfirmText.ToolTip = s.Approval;
        ConfirmAction.Content = s.Review ? "核对并继续" : "执行一次";
        ConfirmAction.Tag = s.ApprovalId;
        ConfirmAction.IsEnabled = !s.Paused && !s.ListeningHold && !frame.Stale;
        if (s.Approval != null && compact) SetCompact(false);
        DrawSelection(s.Selection?.Resolve(frame),frame);
        DrawPointer(s.Pointer,frame);
    }

    void DrawSelection(Element? item,Scene frame)
    {
        SelectedObject.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        if (item == null) return;
        double k = Math.Min(Picture.ActualWidth/frame.Width,Picture.ActualHeight/frame.Height);
        Canvas.SetLeft(SelectedObject,(Picture.ActualWidth-frame.Width*k)/2 + item.X*k);
        Canvas.SetTop(SelectedObject,(Picture.ActualHeight-frame.Height*k)/2 + item.Y*k);
        SelectedObject.Width = item.W*k;
        SelectedObject.Height = item.H*k;
    }

    void DrawPointer(Act? action,Scene frame)
    {
        Crosshair.Visibility = Visibility.Collapsed;
        if (action == null || frame.Stale) return;
        double x = action.X, y = action.Y;
        var obj = frame.Items.FirstOrDefault(i => i.Id == action.Id);
        if (obj != null) { x = obj.X + obj.W/2; y = obj.Y + obj.H/2; }
        else if (!action.IsGesture && action.Kind is not ("point" or "windowPoint" or "fill")) return;
        double k = Math.Min(Picture.ActualWidth/frame.Width,Picture.ActualHeight/frame.Height);
        Canvas.SetLeft(Crosshair,(Picture.ActualWidth-frame.Width*k)/2+x*k-16);
        Canvas.SetTop(Crosshair,(Picture.ActualHeight-frame.Height*k)/2+y*k-16);
        Crosshair.Visibility = Visibility.Visible;
    }

    void PictureClick(object sender,MouseButtonEventArgs e)
    {
        if (session == null) return;
        var snapshot = session.State;
        var frame = snapshot.ShowingWindow && snapshot.Linked != null ? snapshot.Linked : snapshot.Scene;
        if (frame.Stale || shown != frame.Png || snapshot.Approval != null) return;
        var p = e.GetPosition(Picture);
        double k = Math.Min(Picture.ActualWidth/frame.Width,Picture.ActualHeight/frame.Height);
        int x = (int)Math.Floor((p.X-(Picture.ActualWidth-frame.Width*k)/2)/k);
        int y = (int)Math.Floor((p.Y-(Picture.ActualHeight-frame.Height*k)/2)/k);
        if (x < 0 || x >= frame.Width || y < 0 || y >= frame.Height) return;
        if (frame.Hit(x,y) is { } item)
        {
            if (!session.SelectPreview(frame,item)) { AddLine("控制","请在当前操作完成或停止后重新点选。"); return; }
            Input.Clear();
            AddLine("Duet",session.Target.Kind switch
            {
                "word"=>$"已选中{item.Name}，试试「这段字号16」。",
                "excel"=>$"{item.Name} · {item.Text} {item.Formula}",
                "explorer"=>$"已选中「{item.Name}」。可以打开或查看属性。",
                _=>$"已选中对象 {item.Id}。可以直接说「再大一点」或「这个改成蓝色」。"
            });
        }
        else Input.Text = !snapshot.ShowingWindow && session.Target.Kind != "window" ? $"标记 {x} {y}" : $"点击 {x} {y}";
        Input.Focus();
        Input.CaretIndex = Input.Text.Length;
    }

    void Run(string text)
    {
        if (session == null || changing) return;
        voice.Hush();
        _ = session.Submit(text);
    }
    void SendClick(object sender,RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Input.Text) || changing) return;
        string text = Input.Text;
        Input.Clear();
        Run(text);
    }
    void InputKey(object sender,KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        { e.Handled = true; SendClick(sender,e); }
    }
    void TextChanged(object sender,TextChangedEventArgs e) => Hint.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
    void PauseClick(object sender,RoutedEventArgs e) { if (session != null) Run(session.State.Paused ? "继续" : "暂停"); }
    void StopClick(object sender,RoutedEventArgs e) { voice.Hush(); session?.Stop(); AddLine("控制","已停止。"); }
    void ConfirmClick(object sender,RoutedEventArgs e)
    {
        if (ConfirmAction.Tag is not string id || session==null) return;
        try { session.Confirm(id); }
        catch (InvalidOperationException error) { AddLine("控制",error.Message); }
    }
    void PrevClick(object sender,RoutedEventArgs e) => Run("上一页");
    void NextClick(object sender,RoutedEventArgs e) => Run("下一页");
    void MicClick(object sender,RoutedEventArgs e)
    {
        try { if (voice.Enabled) voice.Stop(); else voice.Start(); }
        catch (Exception ex) { AddLine("语音","语音识别未开启。" + ex.Message); }
    }
    void DragHeader(object sender,MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    void CompactClick(object sender,RoutedEventArgs e) => SetCompact(!compact);
    void SetCompact(bool value)
    {
        compact = value;
        WorkArea.Visibility = Scroll.Visibility = Chips.Visibility = Footer.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        QuickStop.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        CompactButton.Content = compact ? "\uE740" : "\uE73F";
        CompactButton.ToolTip = compact ? "展开面板" : "收起面板";
        Height = compact ? 146 : Math.Min(708,SystemParameters.WorkArea.Height-10);
        Top = Math.Max(SystemParameters.WorkArea.Top, Math.Min(Top,SystemParameters.WorkArea.Bottom-Height));
    }
    void ExitClick(object sender,RoutedEventArgs e) => Close();
    void MinimizeClick(object sender,RoutedEventArgs e) => WindowState = WindowState.Minimized;

    static MenuItem Item(string text, Action action, bool? check = null)
    {
        var item = new MenuItem { Header = text, IsCheckable = check.HasValue, IsChecked = check == true, Padding = new Thickness(9,6,12,6) };
        item.Click += (_,_) => action();
        return item;
    }
    static void OpenMenu(Button sender, params object[] items)
    {
        var menu = new ContextMenu { PlacementTarget = sender, Placement = PlacementMode.Bottom,
            FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 13, MaxHeight = 480, MaxWidth = 440 };
        foreach (var i in items) menu.Items.Add(i);
        menu.IsOpen = true;
    }
    void TargetClick(object sender,RoutedEventArgs e)
    {
        var windows = new MenuItem { Header = "切换到独立窗口任务", Padding = new Thickness(9,6,12,6) };
        foreach (var target in WindowInput.List())
            windows.Items.Add(Item(target.Title,() => _ = Switch(() => Task.FromResult<ITarget>(new WindowTarget(target)))));
        var items = new List<object>();
        if (session?.Target is OfficeDesk { Document:Workspace, Window: var handle } && handle == IntPtr.Zero)
            items.Add(Item("在 PowerPoint 中查看",ShowNative));
        if (session?.Target is OfficeDesk desk)
        {
            if (desk.HasFolder && desk.Kind!="explorer") items.Add(Item("返回资源管理器",()=>Run("返回目录")));
            var opened=new MenuItem {Header="会话中的文档",Padding=new Thickness(9,6,12,6)};
            var names=desk.OpenNames;
            for (int i=0;i<names.Length;i++)
            {
                int index=i+1;
                opened.Items.Add(Item($"{index}   {names[i]}",()=>Run("切换副本 "+index)));
            }
            if (names.Length!=0) items.Add(opened);
        }
        items.Add(Item("打开 Office 工作副本…",OpenPpt));
        items.Add(Item("资源管理器 · 选择目录…",ChooseFolder));
        items.Add(Item("资源管理器 · 从已有窗口读取…",ExplorerWindows));
        items.Add(new Separator());
        items.Add(Item("新建 Word 文档",()=>_ = OpenSource("word")));
        items.Add(Item("新建 Excel 工作簿",()=>_ = OpenSource("excel")));
        items.Add(Item("新建 PowerPoint 演示",()=>_ = OpenSource("ppt")));
        items.Add(new Separator());
        items.Add(Item("连接当前 PowerPoint · 直接编辑",Attach));
        items.Add(windows);
        OpenMenu(TargetButton,items.ToArray());
    }

    async Task OpenSource(string source,string? selected=null)
    {
        if (changing || disposing) return;
        if (session?.Target is not OfficeDesk)
        {
            await Switch(async ()=>await OfficeDesk.Open(source));
        }
        else
        {
            if (session.Committing || session.State.Running || session.State.Thinking)
            { AddLine("控制","请先停止当前任务再新增文档。"); return; }
            changing=true;
            TargetButton.IsEnabled=Send.IsEnabled=SourceAction.IsEnabled=Chips.IsEnabled=FileActions.IsEnabled=false;
            Status.Text="正在连接…";
            try
            {
                await session.AddSource(source);
                if (disposing) return;
                AddLine("Duet",session.Target.Kind switch
                {
                    "word"=>"已连接 Word。试试「第1段改成项目计划」。",
                    "excel"=>"已连接 Excel。试试「A1写入42」「B1公式=A1*2」。",
                    "explorer"=>"已连接目录。点选文件后可打开工作副本。其他副本仍在左上角菜单中。",
                    _=>"已连接 PowerPoint，其他副本已保留。"
                });
                Input.Clear();
            }
            catch (Exception error) { if (!disposing) AddLine("连接",error.GetBaseException().Message); return; }
            finally
            {
                changing=false;
                TargetButton.IsEnabled=Send.IsEnabled=SourceAction.IsEnabled=Chips.IsEnabled=FileActions.IsEnabled=true;
                PaintState();
            }
        }
        if (selected!=null && session?.Target.Kind=="explorer" &&
            session.Target.Title.Equals(source,StringComparison.OrdinalIgnoreCase))
        {
            await session.Submit("筛选 "+selected);
            var frame=session.State.Scene;
            var item=frame.Items.FirstOrDefault(i=>i.Name.Equals(selected,StringComparison.OrdinalIgnoreCase));
            if (item!=null) session.SelectPreview(frame,item);
        }
    }

    void ChooseFolder()
    {
        var dialog=new OpenFolderDialog { Title="选择资源管理器工作目录" };
        if (dialog.ShowDialog(this)==true) _=OpenSource(dialog.FolderName);
    }
    async void ExplorerWindows()
    {
        try
        {
            var views=await FolderTarget.Windows();
            if (views.Length==0) { AddLine("连接","没有可读取的本地资源管理器窗口。可以直接选择目录。"); return; }
            OpenMenu(TargetButton,views.Select(v=>(object)Item(v.Path,async ()=>
            {
                try { await OpenSource(v.Path,await FolderTarget.Selected(v.Handle,v.Path)); }
                catch(Exception e) { AddLine("连接",e.Message); }
            })).ToArray());
        }
        catch(Exception error) { AddLine("连接",error.Message); }
    }
    void SlideClick(object sender,RoutedEventArgs e) { session?.ShowWindow(false); PaintState(); }
    void LinkedClick(object sender,RoutedEventArgs e) { session?.ShowWindow(true); PaintState(); }
    void UnlinkClick(object sender,RoutedEventArgs e) => SetLinked(null);
    void LinkMenu(Button sender)
    {
        var choices = WindowInput.List();
        var items = new List<object>
        {
            new MenuItem { Header = "与当前会话一起使用 · 窗口操作逐次确认", IsEnabled = false },
            new MenuItem { Header = model && share ? "模型可以看到所选窗口的画面" : "当前不会向模型发送窗口画面", IsEnabled = false },
            new Separator()
        };
        foreach (var choice in choices.OrderByDescending(c => c.Handle == Current.Target.Window))
        {
            string label = (choice.Handle == Current.Target.Window ? "当前 PowerPoint · " : "") + choice.Title;
            items.Add(Item(label,() => SetLinked(choice)));
        }
        OpenMenu(sender,items.ToArray());
    }

    async void SetLinked(WindowChoice? choice)
    {
        if (changing || session?.Target is not OfficeDesk) return;
        if (session.State.Running || session.State.Thinking || session.Committing)
        { AddLine("控制","请先停止当前任务，再更换关联窗口。"); return; }
        WindowTarget? window = null;
        changing = true;
        TargetButton.IsEnabled = Send.IsEnabled = SourceAction.IsEnabled = Chips.IsEnabled = false;
        try
        {
            if (choice != null) window = new WindowTarget(choice);
            await session.Link(window);
            window = null;
            if (disposing) return;
            MakeChips();
            AddLine("Duet",choice == null ? "已解除窗口关联，保留当前工作区。" :
                "已关联「" + choice.Title + "」。可参考画面操作当前对象，点击或滚动窗口前会请你确认。");
        }
        catch (Exception ex) { if (!disposing) AddLine("连接",ex.GetBaseException().Message); }
        finally
        {
            window?.Dispose();
            changing = false;
            TargetButton.IsEnabled = Send.IsEnabled = SourceAction.IsEnabled = Chips.IsEnabled = true;
            PaintState();
        }
    }
    void FileClick(object sender,RoutedEventArgs e) => OpenPpt();
    void NewWordClick(object sender,RoutedEventArgs e) => _=OpenSource("word");
    void NewExcelClick(object sender,RoutedEventArgs e) => _=OpenSource("excel");
    void FolderClick(object sender,RoutedEventArgs e) => ChooseFolder();
    void IgnoreClick(object sender,MouseButtonEventArgs e) => e.Handled = true;
    void AttachClick(object sender,RoutedEventArgs e) => Attach();
    void Attach() => _ = Switch(async () => await OfficeDesk.Open(attach:true));
    async void ShowNative()
    {
        if (changing || session?.Target is not OfficeDesk { Document:Workspace ws }) return;
        if (session.State.Running || session.State.Thinking || session.Committing)
        { AddLine("控制","请在本次操作结束或停止后打开原生窗口。"); return; }
        changing = true;
        try
        {
            await ws.ShowPowerPoint();
            MakeChips();
            AddLine("Duet","已在 PowerPoint 中显示这份文稿。现在修改会同步到该窗口，可直接在 Office 里保存。");
        }
        catch (Exception ex) { AddLine("连接",ex.GetBaseException().Message); }
        finally { changing = false; PaintState(); }
    }
    void OpenPpt()
    {
        var dialog = new OpenFileDialog { Title = "选择 Office 工作副本", Filter = "Office 文档|*.docx;*.xlsx;*.pptx|Word|*.docx|Excel|*.xlsx|PowerPoint|*.pptx" };
        if (dialog.ShowDialog(this) == true)
            _ = OpenSource(dialog.FileName);
    }

    async void SourceClick(object sender,RoutedEventArgs e)
    {
        if (session?.Target is not OfficeDesk ws) return;
        if (ws.Kind=="explorer") { Run("查看属性"); return; }
        try
        {
            var original=ws.Document;
            var dialog = new SaveFileDialog { Filter = $"{OfficeDesk.AppName(ws.Kind)}|*{ws.Extension}", DefaultExt = ws.Extension,
                FileName = Path.GetFileNameWithoutExtension(ws.Title) + " - Duet"+ws.Extension, Title = "另存为新的文件" };
            if (dialog.ShowDialog(this) != true || session.State.Running || session.State.Thinking || session.Committing) return;
            changing = true;
            TargetButton.IsEnabled = SourceAction.IsEnabled = false;
            try
            {
                if (ws.Document!=original) throw new InvalidOperationException("目标已切换，请重新选择保存路径。");
                await ws.Save(dialog.FileName,default);
                AddLine("已保存",dialog.FileName);
            }
            finally { changing = false; TargetButton.IsEnabled = SourceAction.IsEnabled = true; }
        }
        catch (Exception ex) { AddLine("目标",ex.Message); }
    }

    void SettingsClick(object sender,RoutedEventArgs e)
    {
        var refMenu = new MenuItem { Header = reference == null ? "前台参考窗口" : "参考 · "+reference.Title,
            Padding = new Thickness(9,6,12,6), IsEnabled = model && share };
        refMenu.Items.Add(Item("使用后台目标画面",() => SetReference(null),reference == null));
        foreach (var target in WindowInput.List())
            refMenu.Items.Add(Item(target.Title,() => SetReference(target),reference?.Window == target.Handle));
        var speed = new MenuItem { Header = "动作间隔", Padding = new Thickness(9,6,12,6) };
        foreach ((int delay,string label) in new[] { (0,"快速"),(350,"标准 · 350 毫秒"),(1000,"慢速 · 1 秒") })
            speed.Items.Add(Item(label,() => { pace = delay; if (session != null) session.Pace = pace; },pace == delay));
        OpenMenu((Button)sender,
            Item("模型协作 · 使用本机 Codex 登录",() =>
            {
                model = !model;
                session?.ConfigureModel(model,share);
                if (!model) SetReference(null);
            },model),
            Item("允许模型查看选中目标的画面",() =>
            {
                share = !share;
                session?.ConfigureModel(model,share);
                if (!share) SetReference(null);
            },share),refMenu,new Separator(),
            Item("朗读前台回复",() => { voice.ReadAloud = !voice.ReadAloud; if (!voice.ReadAloud) voice.Hush(); },voice.ReadAloud),
            Item("保持置顶",() => Topmost = !Topmost, Topmost),speed,
            Item("清除标记",() => session?.HidePointer()));
    }

    void SetReference(WindowChoice? choice)
    {
        referenceImage = null;
        reference?.Dispose();
        reference = null;
        if (choice == null) return;
        try { reference = new WindowTarget(choice); AddLine("前台","提问时参考「"+choice.Title+"」的画面。"); }
        catch (Exception ex) { AddLine("前台",ex.Message); }
    }
}
