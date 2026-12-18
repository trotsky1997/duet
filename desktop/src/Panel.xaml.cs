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
    public Duplex Current => session ?? throw new InvalidOperationException(I18n.T("Panel.NoTarget"));
    static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public Panel(string? presentation = null)
    {
        InitializeComponent();
        if (I18n.IsEnglish) FontFamily = new FontFamily("Segoe UI");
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
            Dispatcher.BeginInvoke(() => { voice.Hush(); AddLine("控制",I18n.T("Panel.EmergencyStop")); });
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
        return MessageBox.Show(this,I18n.T("Panel.Discard"),"Duet",MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    async Task Switch(Func<Task<ITarget>> create)
    {
        if (changing || !MayDiscard()) return;
        changing = true;
        session?.Stop();
        ITarget? next = null;
        TargetButton.IsEnabled = Send.IsEnabled = SourceAction.IsEnabled = false;
        Status.Text = I18n.T("Panel.ConnectingTarget");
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
                    streaming = new TextBlock { Margin = new Thickness(I18n.IsEnglish ? 79 : 50,4,0,6), FontSize = 13.5,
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
            EmptyTitle.Text = I18n.T("Core.NewPresentation");
            EmptyDescription.Text = I18n.T("Panel.NewPresentationHint");
            FileActions.Visibility = Visibility.Visible;
            AddLine("Duet",session.Target.Kind switch
            {
                "ppt" when session.Target.Window != IntPtr.Zero => I18n.T("Panel.AttachedPowerPoint"),
                "ppt" when scene.Items.All(i => string.IsNullOrEmpty(i.Text)) => I18n.T("Panel.BlankPowerPoint"),
                "ppt" => I18n.T("Panel.PowerPointCopy"),
                "word" => I18n.T("Panel.WordHint"),
                "excel" => I18n.T("Panel.ExcelHint"),
                "explorer" => I18n.T("Panel.ExplorerHint"),
                _ => I18n.T("Panel.WindowHint")
            });
            MakeChips();
        }
        catch (Exception ex)
        {
            AddLine("连接",ex.GetBaseException().Message);
            if (session == null)
            {
                Status.Text = I18n.T("Panel.ConnectionFailed");
                EmptyTitle.Text = I18n.T("Panel.Disconnected");
                EmptyDescription.Text = I18n.T("Panel.DisconnectedHint");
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
        void Chip(string label, Action<Button> action, bool highlight = false)
        {
            var button = new Button { Style = (Style)FindResource("Chip"), Content = label };
            if (highlight) { button.Background = Ink("#FCE6DB"); button.Foreground = Ink("#994322"); }
            button.Click += (_,_) => action(button);
            Chips.Children.Add(button);
        }
        void Link() => Chip(Current.State.Linked == null ? I18n.T("Panel.Link") : I18n.T("Panel.ChangeLink"), LinkMenu);
        void Command(string label, string english, string chinese) =>
            Chip(label, _ => Run(I18n.IsEnglish ? english : chinese));
        void Back() => Command(I18n.T("Panel.Back"), "Back to Explorer", "返回目录");
        void Undo() => Command(I18n.T("Panel.Undo"), "Undo", "撤销");
        void EnlargeTitle() => Command(I18n.T("Panel.EnlargeTitle"), "Enlarge title", "标题放大");
        void Progress() => Command(I18n.T("Panel.Progress"), "Status", "进度");
        switch (Current.Target.Kind)
        {
            case "explorer":
                Command(I18n.T("Panel.OpenSelected"), "Open selected", "打开选中");
                Command(I18n.T("Panel.Up"), "Up one level", "上一级");
                Command(I18n.T("Panel.Refresh"), "Refresh", "刷新");
                Link();
                break;
            case "word" or "excel":
                if (folder) Back();
                else Chip(I18n.T("Panel.OpenFile"), _ => OpenPpt());
                Link();
                Command(I18n.T("Panel.ReadSelection"), "Read selection", "读取选中");
                Undo();
                break;
            case "ppt" when folder:
                Back();
                Link();
                EnlargeTitle();
                Undo();
                break;
            case "ppt":
                if (Current.State.Linked == null && Current.Target.Window == IntPtr.Zero)
                {
                    Chip(I18n.T("Panel.ShowNative"), _ => ShowNative(), highlight:true);
                    Link();
                }
                else
                {
                    Link();
                    EnlargeTitle();
                }
                Undo();
                Progress();
                break;
            default:
                Chip(I18n.T("Panel.Mark"), _ => AddLine("Duet", I18n.T("Panel.MarkHint")));
                Chip(I18n.T("Panel.AskScreen"), _ => Run(I18n.T("Panel.ScreenQuestion")));
                Progress();
                break;
        }
    }

    static string Speaker(string role) => role switch
    {
        "你" => I18n.T("Panel.Speaker.User"),
        "助手" => I18n.T("Panel.Speaker.Assistant"),
        "控制" => I18n.T("Panel.Speaker.Control"),
        "前台" => I18n.T("Panel.Speaker.Chat"),
        "后台" => I18n.T("Panel.Speaker.Task"),
        "语音" => I18n.T("Panel.Speaker.Voice"),
        "连接" => I18n.T("Panel.Speaker.Connection"),
        "回读" => I18n.T("Panel.Speaker.Result"),
        "已保存" => I18n.T("Panel.Speaker.Saved"),
        "目标" => I18n.T("Panel.Speaker.Target"),
        _ => role
    };

    void AddLine(string role,string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var line = new Grid { Margin = new Thickness(1,4,0,6) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(I18n.IsEnglish ? 78 : 49) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var label = new TextBlock { Text = Speaker(role), Foreground = Ink(role switch { "后台" => "#367663",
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
            SourceAction.Content=kind=="explorer" ? I18n.T("Panel.Properties") : I18n.T("Panel.SaveCopy");
            Prev.Visibility=Next.Visibility=kind=="window" ? Visibility.Collapsed : Visibility.Visible;
            SourceIcon.Text=kind switch { "explorer"=>"\uE8B7","excel"=>"\uE80A","word"=>"\uE8A5","ppt"=>"\uE8A1",_=>"\uE737" };
            SourceIcon.Foreground=Ink(kind switch { "excel"=>"#147650","word"=>"#2E60A7","explorer"=>"#A66A12","ppt"=>"#BC4522",_=>"#444956" });
            ShowSlide.Content=kind=="ppt" ? I18n.T("Panel.Slide") : OfficeDesk.AppName(kind);
            MakeChips();
        }
        var frame = s.ShowingWindow && s.Linked != null ? s.Linked : s.Scene;
        LinkedBar.Visibility = s.Linked == null ? Visibility.Collapsed : Visibility.Visible;
        if (s.Linked != null)
        {
            LinkedName.Text = I18n.T("Panel.LinkedWindowName", s.LinkedTitle);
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
        string header = s.ListeningHold ? I18n.T("Panel.ListeningHold") : s.Thinking ? I18n.T("Panel.Thinking") : s.Paused ? I18n.T("Panel.Paused") :
            s.Approval != null ? (s.Review ? I18n.T("Panel.AwaitReview") : I18n.T("Panel.AwaitApproval")) :
            s.Running ? I18n.T("Panel.Working") : voice.Enabled ? I18n.T("Panel.Listening") : I18n.T("Panel.Ready");
        if (header != lastHeader)
        {
            lastHeader = header;
            FrontState.Text = header;
            Dot.Fill = Ink(s.Paused ? "#DA8A47" : s.Running || s.Thinking ? "#746CAF" : "#44927C");
        }
        string mode = (model ? (share ? (s.Linked != null ? I18n.T("Panel.ShareLinked") : I18n.T("Panel.ShareTarget")) : I18n.T("Panel.ShareText")) : I18n.T("Panel.Local")) +
            (reference != null && share && model ? I18n.T("Panel.ReferenceSuffix") : "");
        if (mode != lastMode) { Mode.Text = mode; lastMode = mode; }
        if (voice.Enabled != lastMic)
        {
            lastMic = voice.Enabled;
            Mic.Background = voice.Enabled ? Ink("#FCE6DB") : Brushes.Transparent;
            Mic.Foreground = voice.Enabled ? Ink("#A74925") : Ink("#444956");
        }
        if (voice.Enabled) Hint.Text = partial ?? I18n.T("Panel.ListeningHint");
        else Hint.Text = I18n.T("Panel.InputHint");
        bool ppt = session.Target.Kind == "ppt";
        bool blank = ppt && !s.ShowingWindow && frame.Pages == 1 && frame.Items.Length == 2 && frame.Items.All(i => i.Text == "") &&
            session.Target.Title == I18n.T("Core.NewPresentation");
        EmptySlide.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
        SourceTitle.Text=kind switch
        {
            "explorer"=>I18n.T("Panel.FolderName", new DirectoryInfo(session.Target.Title).Name),
            "word" or "excel"=>OfficeDesk.AppName(kind)+" · "+session.Target.Title,
            "ppt"=>blank ? "Microsoft PowerPoint" : session.Target.Window==IntPtr.Zero ? I18n.T("Panel.CopyName", session.Target.Title) : I18n.T("Panel.AttachedName", session.Target.Title),
            _=>session.Target.Title
        };
        PageStatus.Text = s.ShowingWindow ? I18n.T("Panel.LinkedWindow") : kind == "window" ? I18n.T("Panel.Background") :
            kind is "word" or "excel" ? I18n.T("Panel.GroupNumber", frame.Page, frame.Pages) :
            I18n.T("Panel.PageNumber", frame.Page, frame.Pages);
        SourceTitle.ToolTip = session.Target.Title;
        SourceAction.IsEnabled = !(s.Running || s.Thinking || session.Committing) && (kind!="explorer" || s.Selection!=null);
        Prev.IsEnabled = s.Scene.Page > 1 && s.Approval == null;
        Next.IsEnabled = s.Scene.Page < s.Scene.Pages && s.Approval == null;
        Status.Text = s.ListeningHold && s.Running ? I18n.T("Panel.AwaitInput") : s.Status;
        Status.ToolTip = s.Status;
        PauseButton.IsEnabled = s.Running;
        PauseButton.Content = s.Paused ? "\uE768" : "\uE769";
        StopButton.IsEnabled = s.Running || s.Thinking || voice.ReadAloud;
        Stale.Visibility = frame.Stale ? Visibility.Visible : Visibility.Collapsed;
        ConfirmBar.Visibility = s.Approval != null ? Visibility.Visible : Visibility.Collapsed;
        Chips.Visibility = s.Approval != null || compact ? Visibility.Collapsed : Visibility.Visible;
        ConfirmText.Text = s.Approval;
        ConfirmText.ToolTip = s.Approval;
        ConfirmAction.Content = s.Review ? I18n.T("Panel.ReviewContinue") : I18n.T("Panel.RunOnce");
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
            if (!session.SelectPreview(frame,item)) { AddLine("控制",I18n.T("Panel.WaitBeforeSelecting")); return; }
            Input.Clear();
            AddLine("Duet",session.Target.Kind switch
            {
                "word"=>I18n.T("Panel.WordSelected", item.Name),
                "excel"=>$"{item.Name} · {item.Text} {item.Formula}",
                "explorer"=>I18n.T("Panel.ExplorerSelected", item.Name),
                _=>I18n.T("Panel.ItemSelected", item.Id)
            });
        }
        else
        {
            bool mark = !snapshot.ShowingWindow && session.Target.Kind != "window";
            string command = I18n.IsEnglish ? (mark ? "point" : "click") : (mark ? "标记" : "点击");
            Input.Text = $"{command} {x} {y}";
        }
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
    void PauseClick(object sender,RoutedEventArgs e) { if (session != null) Run(I18n.IsEnglish ? (session.State.Paused ? "Resume" : "Pause") : (session.State.Paused ? "继续" : "暂停")); }
    void StopClick(object sender,RoutedEventArgs e) { voice.Hush(); session?.Stop(); AddLine("控制",I18n.T("Panel.Stopped")); }
    void ConfirmClick(object sender,RoutedEventArgs e)
    {
        if (ConfirmAction.Tag is not string id || session==null) return;
        try { session.Confirm(id); }
        catch (InvalidOperationException error) { AddLine("控制",error.Message); }
    }
    void PrevClick(object sender,RoutedEventArgs e) => Run(I18n.IsEnglish ? "Previous page" : "上一页");
    void NextClick(object sender,RoutedEventArgs e) => Run(I18n.IsEnglish ? "Next page" : "下一页");
    void MicClick(object sender,RoutedEventArgs e)
    {
        try { if (voice.Enabled) voice.Stop(); else voice.Start(); }
        catch (Exception ex) { AddLine("语音",I18n.T("Panel.SpeechFailed", ex.Message)); }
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
        CompactButton.ToolTip = compact ? I18n.T("Panel.Expand") : I18n.T("Panel.Collapse");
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
            FontFamily = new FontFamily(I18n.IsEnglish ? "Segoe UI" : "Microsoft YaHei UI"), FontSize = 13, MaxHeight = 480, MaxWidth = 440 };
        foreach (var i in items) menu.Items.Add(i);
        menu.IsOpen = true;
    }
    void TargetClick(object sender,RoutedEventArgs e)
    {
        var windows = new MenuItem { Header = I18n.T("Panel.WindowMenu"), Padding = new Thickness(9,6,12,6) };
        foreach (var target in WindowInput.List())
            windows.Items.Add(Item(target.Title,() => _ = Switch(() => Task.FromResult<ITarget>(new WindowTarget(target)))));
        var items = new List<object>();
        if (session?.Target is OfficeDesk { Document:Workspace, Window: var handle } && handle == IntPtr.Zero)
            items.Add(Item(I18n.T("Panel.ShowNative"),ShowNative));
        if (session?.Target is OfficeDesk desk)
        {
            if (desk.HasFolder && desk.Kind!="explorer") items.Add(Item(I18n.T("Panel.BackExplorer"),()=>Run(I18n.IsEnglish ? "Back to Explorer" : "返回目录")));
            var opened=new MenuItem {Header=I18n.T("Panel.OpenDocuments"),Padding=new Thickness(9,6,12,6)};
            var names=desk.OpenNames;
            for (int i=0;i<names.Length;i++)
            {
                int index=i+1;
                opened.Items.Add(Item($"{index}   {names[i]}",()=>Run((I18n.IsEnglish ? "Switch copy " : "切换副本 ") + index)));
            }
            if (names.Length!=0) items.Add(opened);
        }
        items.Add(Item(I18n.T("Panel.OpenOffice"),OpenPpt));
        items.Add(Item(I18n.T("Panel.ChooseFolder"),ChooseFolder));
        items.Add(Item(I18n.T("Panel.FromWindow"),ExplorerWindows));
        items.Add(new Separator());
        items.Add(Item(I18n.T("Panel.CreateDocument"),()=>_ = OpenSource("word")));
        items.Add(Item(I18n.T("Panel.CreateWorkbook"),()=>_ = OpenSource("excel")));
        items.Add(Item(I18n.T("Panel.CreatePresentation"),()=>_ = OpenSource("ppt")));
        items.Add(new Separator());
        items.Add(Item(I18n.T("Panel.EditActive"),Attach));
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
            { AddLine("控制",I18n.T("Panel.StopBeforeAdding")); return; }
            changing=true;
            TargetButton.IsEnabled=Send.IsEnabled=SourceAction.IsEnabled=Chips.IsEnabled=FileActions.IsEnabled=false;
            Status.Text=I18n.T("Panel.Connecting");
            try
            {
                await session.AddSource(source);
                if (disposing) return;
                AddLine("Duet",session.Target.Kind switch
                {
                    "word"=>I18n.T("Panel.AddWord"),
                    "excel"=>I18n.T("Panel.AddExcel"),
                    "explorer"=>I18n.T("Panel.AddExplorer"),
                    _=>I18n.T("Panel.AddPowerPoint")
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
            await session.Submit((I18n.IsEnglish ? "Filter " : "筛选 ") + selected);
            var frame=session.State.Scene;
            var item=frame.Items.FirstOrDefault(i=>i.Name.Equals(selected,StringComparison.OrdinalIgnoreCase));
            if (item!=null) session.SelectPreview(frame,item);
        }
    }

    void ChooseFolder()
    {
        var dialog=new OpenFolderDialog { Title=I18n.T("Panel.FolderDialog") };
        if (dialog.ShowDialog(this)==true) _=OpenSource(dialog.FolderName);
    }
    async void ExplorerWindows()
    {
        try
        {
            var views=await FolderTarget.Windows();
            if (views.Length==0) { AddLine("连接",I18n.T("Panel.NoWindows")); return; }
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
            new MenuItem { Header = I18n.T("Panel.LinkDetails"), IsEnabled = false },
            new MenuItem { Header = model && share ? I18n.T("Panel.ModelSeesWindow") : I18n.T("Panel.ModelNoWindow"), IsEnabled = false },
            new Separator()
        };
        foreach (var choice in choices.OrderByDescending(c => c.Handle == Current.Target.Window))
        {
            string label = (choice.Handle == Current.Target.Window ? I18n.T("Panel.ActivePowerPoint") : "") + choice.Title;
            items.Add(Item(label,() => SetLinked(choice)));
        }
        OpenMenu(sender,items.ToArray());
    }

    async void SetLinked(WindowChoice? choice)
    {
        if (changing || session?.Target is not OfficeDesk) return;
        if (session.State.Running || session.State.Thinking || session.Committing)
        { AddLine("控制",I18n.T("Panel.StopBeforeLink")); return; }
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
            AddLine("Duet",choice == null ? I18n.T("Panel.Unlinked") :
                I18n.T("Panel.WindowLinked", choice.Title));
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
        { AddLine("控制",I18n.T("Panel.StopBeforeOpening")); return; }
        changing = true;
        try
        {
            await ws.ShowPowerPoint();
            MakeChips();
            AddLine("Duet",I18n.T("Panel.NativeOpen"));
        }
        catch (Exception ex) { AddLine("连接",ex.GetBaseException().Message); }
        finally { changing = false; PaintState(); }
    }
    void OpenPpt()
    {
        var dialog = new OpenFileDialog { Title = I18n.T("Panel.OpenDialog"), Filter = I18n.T("Panel.FileTypes") + "|*.docx;*.xlsx;*.pptx|Word|*.docx|Excel|*.xlsx|PowerPoint|*.pptx" };
        if (dialog.ShowDialog(this) == true)
            _ = OpenSource(dialog.FileName);
    }

    async void SourceClick(object sender,RoutedEventArgs e)
    {
        if (session?.Target is not OfficeDesk ws) return;
        if (ws.Kind=="explorer") { Run(I18n.IsEnglish ? "Properties" : "查看属性"); return; }
        try
        {
            var original=ws.Document;
            var dialog = new SaveFileDialog { Filter = $"{OfficeDesk.AppName(ws.Kind)}|*{ws.Extension}", DefaultExt = ws.Extension,
                FileName = Path.GetFileNameWithoutExtension(ws.Title) + " - Duet"+ws.Extension, Title = I18n.T("Panel.SaveDialog") };
            if (dialog.ShowDialog(this) != true || session.State.Running || session.State.Thinking || session.Committing) return;
            changing = true;
            TargetButton.IsEnabled = SourceAction.IsEnabled = false;
            try
            {
                if (ws.Document!=original) throw new InvalidOperationException(I18n.T("Panel.TargetChanged"));
                await ws.Save(dialog.FileName,default);
                AddLine("已保存",dialog.FileName);
            }
            finally { changing = false; TargetButton.IsEnabled = SourceAction.IsEnabled = true; }
        }
        catch (Exception ex) { AddLine("目标",ex.Message); }
    }

    void SettingsClick(object sender,RoutedEventArgs e)
    {
        var languages = new MenuItem { Header = I18n.T("Desktop.LanguageNext"), Padding = new Thickness(9,6,12,6) };
        Desktop.AddLanguages(languages, message => AddLine("Duet", message));
        var refMenu = new MenuItem { Header = reference == null ? I18n.T("Panel.ReferenceWindow") : I18n.T("Panel.ReferenceName", reference.Title),
            Padding = new Thickness(9,6,12,6), IsEnabled = model && share };
        refMenu.Items.Add(Item(I18n.T("Panel.UseTarget"),() => SetReference(null),reference == null));
        foreach (var target in WindowInput.List())
            refMenu.Items.Add(Item(target.Title,() => SetReference(target),reference?.Window == target.Handle));
        var speed = new MenuItem { Header = I18n.T("Panel.ActionDelay"), Padding = new Thickness(9,6,12,6) };
        foreach ((int delay,string label) in new[] { (0,I18n.T("Panel.Fast")),(350,I18n.T("Panel.Normal")),(1000,I18n.T("Panel.Slow")) })
            speed.Items.Add(Item(label,() => { pace = delay; if (session != null) session.Pace = pace; },pace == delay));
        OpenMenu((Button)sender,
            Item(I18n.T("Panel.CodexEnabled"),() =>
            {
                model = !model;
                session?.ConfigureModel(model,share);
                if (!model) SetReference(null);
            },model),
            Item(I18n.T("Panel.ShareImage"),() =>
            {
                share = !share;
                session?.ConfigureModel(model,share);
                if (!share) SetReference(null);
            },share),refMenu,new Separator(),
            Item(I18n.T("Panel.ReadAloud"),() => { voice.ReadAloud = !voice.ReadAloud; if (!voice.ReadAloud) voice.Hush(); },voice.ReadAloud),
            Item(I18n.T("Panel.OnTop"),() => Topmost = !Topmost, Topmost),speed,
            Item(I18n.T("Panel.ClearMarker"),() => session?.HidePointer()),
            new Separator(),languages);
    }

    void SetReference(WindowChoice? choice)
    {
        referenceImage = null;
        reference?.Dispose();
        reference = null;
        if (choice == null) return;
        try { reference = new WindowTarget(choice); AddLine("前台",I18n.T("Panel.ReferenceSelected", choice.Title)); }
        catch (Exception ex) { AddLine("前台",ex.Message); }
    }
}
