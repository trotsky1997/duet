using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using BackgroundAutomation;

namespace Duet;

internal interface ILiveInput
{
    Stream Microphone {get;}
    void Say(string text);
    void Hush();
    void Log(string kind,string value);
    long Milliseconds {get;}
}

public partial class Desktop : Window
{
    internal OfficeDesk? Desk;
    internal Duplex? Core;
    readonly Voice voice=new(){ReadAloud=true};
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(90)};
    readonly Stopwatch live=Stopwatch.StartNew();
    readonly EmergencyStop stop;
    readonly ILiveInput? rig;
    bool connecting,closed,model,opening,isExample,hasReadback;
    string interim="",detail="";
    string? approve;
    int pace=850;
    internal int Recognized;
    internal string LastHeard="";
    internal Desktop(ILiveInput? take=null)
    {
        rig=take; InitializeComponent();
        var screen=SystemParameters.WorkArea;
        Height=Math.Max(MinHeight,Math.Min(Height,screen.Height-30));
        Left=screen.Right-Width-16;Top=screen.Top+Math.Max(0,(screen.Height-Height)/2);
        if(rig!=null){model=true;pace=1220;ShowActivated=false;}
        Input.TextChanged+=(_,_)=>Hint.Visibility=Input.Text.Length==0?Visibility.Visible:Visibility.Hidden;
        stop=new EmergencyStop(()=>Dispatch(()=>Cancel()));
        clock.Tick+=(_,_)=>Refresh(); clock.Start();
        voice.Onset+=()=>{
            Core?.SpeechStart();rig?.Hush();rig?.Log("speech","onset");
            Dispatch(()=>{interim=I18n.T("Desktop.Listening");Refresh();});
        };
        voice.Partial+=s=>Dispatch(()=>interim=s);
        voice.Rejected+=()=>{
            Core?.SpeechRejected();rig?.Log("speech","rejected");
            Dispatch(()=>{interim="";if(Core!=null)Line("系统",I18n.T("Desktop.Repeat"));});
        };
        voice.Failure+=err=>{rig?.Log("speech error",err);Dispatch(()=>Line("系统",err.Split('\n')[0]));};
        voice.Heard+=text=>Dispatch(()=>{
            interim="";
            LastHeard=text;Recognized++;
            rig?.Log("recognized",text);
            Submit(text,true);
        });
        Closed+=(_,_)=>{
            closed=true;clock.Stop();stop.Dispose();voice.Dispose();
            var owned=Core;Core=null;owned?.Dispose();
            if(rig==null)Application.Current.Shutdown();
        };
    }
    static SolidColorBrush B(string color)=>new((Color)ColorConverter.ConvertFromString(color));
    void Dispatch(Action run){if(!closed)Dispatcher.BeginInvoke(()=>{if(!closed)run();});}
    public async Task Connect(string source,bool sample=false)
    {
        if(connecting)return;
        connecting=true;
        StartPage.IsEnabled=false;
        WelcomeStatus.Text=I18n.T("Desktop.Connecting");
        try{
            if(sample&&rig==null){
                var folder=Path.Combine(Path.GetTempPath(),"Duet-"+Guid.NewGuid().ToString("N")[..8],I18n.T("Logic.ExampleFolder"));
                Directory.CreateDirectory(folder);
                ExtractExample(folder);
                source=folder;
                model=true;
                pace=1220;
            }
            var desk=Directory.Exists(source)?await OfficeDesk.Project(source,rig!=null,sample):await OfficeDesk.Native(source,rig!=null);
            try{
                var scene=await desk.Observe(default);
                if(closed){desk.Dispose();return;}
                Desk=desk;
                Core=new Duplex(desk,scene){AllowModel=model,ShareImage=false,Pace=pace};
                Core.Message+=FromAgent;
                Core.PartialReply+=s=>Dispatch(()=>interim=s);
            }catch{desk.Dispose(); throw;}
            StartPage.Visibility=Visibility.Collapsed;
            TargetBar.Visibility=Tools.Visibility=Visibility.Visible;
            Thread.Children.Clear();
            isExample=sample;
            int count=Core.State.Scene.Items.Length;
            detail=!desk.HasFolder?I18n.T("Desktop.Connected"):
                count==1?I18n.T("Desktop.OneItem"):I18n.T("Desktop.Items",count);
            Line("系统",sample?I18n.T("Desktop.ExampleFound"):desk.HasFolder?I18n.T("Desktop.SelectFile"):I18n.T("Desktop.Start"));
            if(rig==null){Activate();Input.Focus();}
            live.Restart();Refresh();
        }catch(Exception e){
            WelcomeStatus.Text=e.Message;
            if(rig!=null)throw;
        }finally{connecting=false;StartPage.IsEnabled=true;}
    }

    internal static void ExtractExample(string folder){
        foreach(var name in new[]{I18n.WorkbookName,I18n.DeckName}){
            using var input=typeof(Desktop).Assembly.GetManifestResourceStream($"Duet.{I18n.Locale}.Source{Path.GetExtension(name)}")
                ??throw new FileNotFoundException(I18n.T("Desktop.MissingSample"));
            using var output=new FileStream(Path.Combine(folder,name),FileMode.CreateNew,FileAccess.Write);
            input.CopyTo(output);
        }
    }
    internal void BeginListening(){
        if(rig!=null)voice.Start(rig.Microphone,false);else voice.Start();
        Refresh();
    }
    void Submit(string msg,bool speech=false)
    {
        if(Core==null||opening||string.IsNullOrWhiteSpace(msg))return;
        if(!speech){voice.Hush();rig?.Hush();}
        if(speech && I18n.IsEnglish){
            msg=char.ToUpperInvariant(msg[0])+msg[1..];
            if(Regex.IsMatch(msg,@"^(How|Why|What|Which|When|Where)\b",RegexOptions.IgnoreCase)
                && !msg.EndsWith('?'))msg+="?";
        }
        if(Regex.IsMatch(msg,@"(多少|最高|最低|为什么)$"))msg+="？";
        if(msg.StartsWith("打开")||msg.StartsWith("Open ",StringComparison.OrdinalIgnoreCase)){
            hasReadback=false;
            detail=I18n.T("Desktop.Opening");
        }
        _=Core.Submit(msg,speech);
        Refresh();
    }
    // Only the bundled samples give columns D and E a fixed currency and percentage meaning.
    string FormatReadback(string message)
    {
        var cells=message.Split(" · ");
        if(isExample && cells.Length==2 && Regex.IsMatch(cells[0],@"^[DE]\d+$") &&
           decimal.TryParse(cells[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var value)){
            var culture=CultureInfo.GetCultureInfo(I18n.Locale);
            if(cells[0][0]=='E')message=cells[0]+" · "+value.ToString("P1",culture).Replace(" ","");
            else if(I18n.IsEnglish)message=cells[0]+" · "+value.ToString("C0",culture);
        }
        return I18n.T("Desktop.Readback",message);
    }
    void FromAgent(string role,string msg)
    {
        rig?.Log(role,msg);
        Dispatch(()=>{
            if(role=="回读"){
                hasReadback=Desk?.Kind=="excel";
                detail=hasReadback?FormatReadback(msg):msg;
            }
            else if(role=="后台"){
                bool verified=Core!=null&&msg==I18n.T("Core.Verified",Core.State.Completed);
                if(!verified&&msg!=I18n.T("Core.Marked"))Line("后台",msg);
                if(Desk?.Kind!="excel"||!hasReadback)detail=msg;
            }else{
                var line=msg;
                if(role=="控制"&&msg==I18n.T("Core.Paused")&&Core!=null){
                    var n=Core.State.Completed;
                    line=n==1?I18n.T("Desktop.PausedOne"):I18n.T("Desktop.PausedMany",n);
                }
                Line(role,line);
                if(role is "前台" or "助手" or "控制"){
                    if(rig!=null)rig.Say(line);
                    else voice.Speak(line);
                }
            }
            Refresh();
        });
    }
    void Line(string who,string text)
    {
        bool me=who=="你",system=who=="系统",assistant=who is "前台" or "助手";
        var wrap=new StackPanel{HorizontalAlignment=me?HorizontalAlignment.Right:HorizontalAlignment.Stretch,Margin=new Thickness(0,4,0,9)};
        var label=who switch {
            "你"=>I18n.T("Desktop.You"),
            "系统"=>I18n.T("Desktop.Workspace"),
            "前台"=>"Duet    /    Codex",
            "控制"=>I18n.T("Desktop.Control"),
            "确认"=>I18n.T("Desktop.Approval"),
            "助手"=>"Duet",
            _=>"Office"
        };
        wrap.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,FontSize=13.5,Foreground=B(me?"#8F4A2C":assistant?"#147B63":"#68707B"),
            Margin=new Thickness(2,0,2,5),HorizontalAlignment=me?HorizontalAlignment.Right:HorizontalAlignment.Left});
        var words=new TextBlock{
            Text=text,FontSize=system?15:17.5,FontWeight=me?FontWeights.Medium:FontWeights.Normal,
            LineHeight=system?23:27,TextWrapping=TextWrapping.Wrap,Foreground=B(system?"#555B66":"#20242F")};
        wrap.Children.Add(new Border{Background=B(me?"#FFE1C9":system?"#F0EFEB":"#FFFFFF"),
            Padding=new Thickness(13,9,13,10),CornerRadius=me?new CornerRadius(15,4,15,15):new CornerRadius(4,15,15,15),Child=words,
            HorizontalAlignment=me?HorizontalAlignment.Right:HorizontalAlignment.Left});
        Thread.Children.Add(wrap);
        if(Thread.Children.Count>70)Thread.Children.RemoveAt(0);
        ThreadScroll.ScrollToEnd();
    }
    void Refresh(){
        if(closed)return;
        var v=Core?.State;
        ClockLabel.Text=v==null?"":TimeSpan.FromMilliseconds(rig?.Milliseconds??live.ElapsedMilliseconds).ToString(@"mm\:ss");
        AudioLabel.Text=rig!=null?I18n.T("Desktop.TestAudio"):voice.Enabled?I18n.T("Desktop.MicOn"):I18n.T("Desktop.MicOff");
        ModeLabel.Text=model?I18n.T("Desktop.CodexText"):I18n.T("Desktop.Local");
        if(v==null||Desk==null)return;
        var k=Desk.Kind;
        var title=Path.GetFileName(Desk.Title);
        if(k!="explorer" && Regex.IsMatch(title,@"\.(xlsx|pptx|docx)$",RegexOptions.IgnoreCase))
            title=Path.GetFileNameWithoutExtension(title);
        TargetTitle.Text=OfficeDesk.AppName(k)+"   /   "+title;
        AppDot.Fill=B(k switch{"excel"=>"#23865C","word"=>"#3965AC","ppt"=>"#D75933",_=>"#C68829"});
        bool listening=v.ListeningHold;
        StateLabel.Text=listening?I18n.T("Desktop.Listening"):v.Thinking?I18n.T("Desktop.Asking"):v.Paused?I18n.T("Core.Paused"):v.Running?v.Status:I18n.T("Desktop.Ready");
        StateLabel.Foreground=B(v.Paused?"#B74B28":v.Running||listening?"#16735C":"#2A313B");
        Hint.Text=interim.Length>0?interim:voice.Enabled?I18n.T("Desktop.ListenHint"):I18n.T("Desktop.Prompt");
        Mic.Background=B(voice.Enabled?"#FFAE76":"#EDECE8");
        Counter.Text=I18n.T("Desktop.Count",v.Completed);
        Hold.Content=v.Paused?I18n.T("Desktop.Resume"):I18n.T("Desktop.Pause");
        Hold.Background=B(v.Paused?"#FFCCA5":"#EFEEE9");
        bool profit=v.Goal.Contains("利润")||v.Goal.Contains("profit",StringComparison.OrdinalIgnoreCase);
        Readout.Text=v.Paused?I18n.T("Desktop.ResumeHint"):
            k=="excel"&&v.Running&&profit&&!hasReadback?I18n.T("Desktop.Calculating"):detail;
        if(v.ApprovalId!=approve){
            approve=v.ApprovalId;
            ConfirmButton.Visibility=approve==null?Visibility.Collapsed:Visibility.Visible;
            if(v.Approval!=null)Line("确认",v.Approval);
        }
    }
    void NewDoc(object sender,RoutedEventArgs e)=>_=Connect((string)((Button)sender).Tag);
    void Example(object sender,RoutedEventArgs e)=>_=Connect("",true);
    void ChooseFile(object sender,RoutedEventArgs e){
        var f=new OpenFileDialog{Filter=I18n.T("Desktop.FileType")+"|*.xlsx;*.docx;*.pptx"};
        if(f.ShowDialog(this)==true)_=Connect(f.FileName);
    }
    void ChooseFolder(object sender,RoutedEventArgs e){
        var f=new OpenFolderDialog();
        if(f.ShowDialog(this)==true)_=Connect(f.FolderName);
    }
    void Key(object sender,KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Send(sender,e);}}
    void Send(object sender,RoutedEventArgs e){var s=Input.Text;Input.Clear();Submit(s);}
    void ToggleMic(object sender,RoutedEventArgs e){
        if(rig!=null)return;
        try{
            if(voice.Enabled){voice.Stop();Core?.SpeechRejected();interim="";}
            else BeginListening();
        }catch(Exception x){Line("控制",x.Message);}
    }
    void PauseTask(object sender,RoutedEventArgs e)=>Submit(Core?.State.Paused==true?I18n.T("Desktop.Resume"):I18n.T("Desktop.Pause"));
    void StopTask(object sender,RoutedEventArgs e)=>Cancel();
    void Cancel(){voice.Hush();rig?.Hush();Core?.Stop();detail=I18n.T("Desktop.Stopped");Refresh();}
    void Undo(object sender,RoutedEventArgs e)=>Submit(I18n.T("Desktop.Undo").ToLowerInvariant());
    void Confirm(object sender,RoutedEventArgs e){try{Core?.Confirm(approve);}catch(Exception err){Line("控制",err.Message);}}
    async void Save(object sender,RoutedEventArgs e){
        if(Desk?.Document==null||Core==null||Core.State.Running||Core.Committing){Line("控制",I18n.T("Desktop.SaveHint"));return;}
        var save=new SaveFileDialog{Filter="Office|*"+Desk.Extension,DefaultExt=Desk.Extension,FileName=I18n.T("Desktop.CopyName")+Desk.Extension};
        var chosen=Desk.Document;
        if(save.ShowDialog(this)!=true)return;
        if(Desk.Document!=chosen||Core.State.Running)return;
        opening=true;
        try{await Desk.Save(save.FileName,default);Line("系统",I18n.T("Desktop.Saved",Path.GetFileName(save.FileName)));}
        catch(Exception exc){Line("控制",exc.Message);}
        finally{opening=false;}
    }
    ContextMenu Menu(params (string label,Action act)[] things){
        ContextMenu menu=new();
        foreach(var (label,act) in things){
            var m=new MenuItem{Header=label,Padding=new Thickness(9,6,9,6)};
            m.Click+=(_,_)=>act();
            menu.Items.Add(m);
        }
        return menu;
    }
    void Switch(object sender,RoutedEventArgs e){
        if(Desk==null||Core==null)return;
        var list=new List<(string,Action)>();
        if(Desk.Kind=="explorer"){
            foreach(var item in Core.State.Scene.Items.Where(x=>x.Role=="文件"&&Regex.IsMatch(x.Name,@"\.(xlsx|pptx|docx)$",RegexOptions.IgnoreCase)))
            {
                var command=I18n.T("Desktop.OpenByName",item.Name);
                list.Add((command,()=>Submit(command)));
            }
        }else if(Desk.HasFolder)list.Add((I18n.T("Desktop.BackToFolder"),()=>Submit(I18n.T("Desktop.BackToFolder"))));
        int id=0;
        foreach(var name in Desk.OpenNames){int n=++id;list.Add((n+"  "+name,()=>Submit(I18n.T("Desktop.SwitchCopy",n))));}
        list.Add((I18n.T("Desktop.NewSession"),()=>StartOther(false)));
        Menu(list.ToArray()).IsOpen=true;
    }
    void StartOther(bool compact){
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
        if(compact)start.ArgumentList.Add("--classic");
        Process.Start(start)?.Dispose();
    }
    void More(object sender,RoutedEventArgs e){
        var menu=Menu(
            (model?I18n.T("Desktop.ModelOff"):I18n.T("Desktop.ModelOn"),()=>{model=!model;Core?.ConfigureModel(model,false);Refresh();}),
            (voice.ReadAloud?I18n.T("Desktop.SpeechOff"):I18n.T("Desktop.SpeechOn"),()=>{voice.ReadAloud=!voice.ReadAloud;voice.Hush();}),
            (I18n.T("Desktop.NewSession"),()=>StartOther(false)),
            (I18n.T("Desktop.Classic"),()=>StartOther(true)));
        var languages=new MenuItem{Header=I18n.T("Desktop.LanguageNext"),Padding=new Thickness(9,6,9,6)};
        AddLanguages(languages,LanguageNotice);
        menu.Items.Add(new Separator());
        menu.Items.Add(languages);
        menu.IsOpen=true;
    }
    void ChooseLanguage(object sender,RoutedEventArgs e){
        var menu=new ContextMenu{PlacementTarget=LanguageButton,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};
        AddLanguages(menu,LanguageNotice);
        menu.IsOpen=true;
    }
    void LanguageNotice(string message){
        if(Core==null)WelcomeStatus.Text=message;
        else Line("系统",message);
    }
    internal static void AddLanguages(ItemsControl menu,Action<string> onMessage){
        foreach(var (id,title) in new[]{
            ("auto",I18n.T("Desktop.SystemLanguage")),
            ("zh-CN",I18n.T("Desktop.Chinese")),
            ("en-US",I18n.T("Desktop.English"))
        }){
            var item=new MenuItem{Header=title,IsCheckable=true,IsChecked=I18n.Preference==id,Padding=new Thickness(9,6,9,6)};
            item.Click+=(_,_)=>SaveLanguage(id,onMessage);
            menu.Items.Add(item);
        }
    }
    static void SaveLanguage(string id,Action<string> onMessage){
        if(id==I18n.Preference)return;
        string message;
        try{
            I18n.SavePreference(id);
            message=I18n.T("Desktop.LanguageSaved");
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){
            message=I18n.T("Desktop.LanguageError",e.Message);
        }
        onMessage(message);
    }
    void MoveWindow(object sender,MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed&&e.OriginalSource is not Button) DragMove();}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void CloseWindow(object sender,RoutedEventArgs e)=>Close();
}
