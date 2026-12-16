using System.Collections.Generic;
using System.Diagnostics;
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
    bool connecting,closed,model,opening;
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
            Dispatch(()=>{interim="正在听…";Refresh();});
        };
        voice.Partial+=s=>Dispatch(()=>interim=s);
        voice.Rejected+=()=>{
            Core?.SpeechRejected();rig?.Log("speech","rejected");
            Dispatch(()=>{interim="";if(Core!=null)Line("系统","没有听清，请再说一遍。");});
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
        WelcomeStatus.Text="正在连接本机 Office…";
        try{
            if(sample&&rig==null){
                var folder=Path.Combine(Path.GetTempPath(),"Duet-"+Guid.NewGuid().ToString("N")[..8],"经营月报");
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
            detail=desk.HasFolder?$"目录中有 {Core.State.Scene.Items.Length} 项":"Office 工作副本已连接";
            Line("系统",sample?"已找到收支明细和月度简报。":desk.HasFolder?"说出要打开的文件名，或点「切换」选择。":"已连接工作副本。说话或输入指令即可开始。");
            if(rig==null){Activate();Input.Focus();}
            live.Restart();Refresh();
        }catch(Exception e){
            WelcomeStatus.Text=e.Message;
            if(rig!=null)throw;
        }finally{connecting=false;StartPage.IsEnabled=true;}
    }

    internal static void ExtractExample(string folder){
        foreach(var name in new[]{"收支明细.xlsx","月度简报.pptx"}){
            using var input=typeof(Desktop).Assembly.GetManifestResourceStream("Duet.Source"+Path.GetExtension(name))
                ??throw new FileNotFoundException("找不到内置示例文件。");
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
        if(Regex.IsMatch(msg,@"(多少|最高|最低|为什么)$"))msg+="？";
        if(msg.StartsWith("打开"))detail="正在连接文档…";
        _=Core.Submit(msg,speech);
        Refresh();
    }
    void FromAgent(string role,string msg)
    {
        rig?.Log(role,msg);
        Dispatch(()=>{
            if(role=="回读"){
                var cells=msg.Split(" · ");
                if(cells.Length==2&&cells[0].StartsWith("E")&&double.TryParse(cells[1],out var number))
                    msg=cells[0]+" · "+number.ToString("P1").Replace(" ","");
                detail="Excel 回读    "+msg;
            }
            else if(role=="后台"){
                if(!msg.StartsWith("已核验")&&!msg.StartsWith("已标"))Line("后台",msg);
                if(Desk?.Kind!="excel"||!detail.StartsWith("Excel 回读"))detail=msg;
            }else{
                var line=msg;
                if(role=="控制"&&msg=="已暂停"&&Core!=null)line="已暂停。已完成 "+Core.State.Completed+" 个动作。";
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
        var label=me?"你":system?"工作区":who=="前台"?"Duet    /    Codex":who=="控制"?"Duet    /    控制":assistant?"Duet":"Office";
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
        AudioLabel.Text=rig!=null?"语音测试输入 · 实时":voice.Enabled?"麦克风已开":"麦克风已关";
        ModeLabel.Text=model?"Codex  ·  文字":"本地指令";
        if(v==null||Desk==null)return;
        var k=Desk.Kind;
        TargetTitle.Text=OfficeDesk.AppName(k)+"   /   "+System.IO.Path.GetFileName(Desk.Title).Replace(".xlsx","").Replace(".pptx","").Replace(".docx","");
        AppDot.Fill=B(k switch{"excel"=>"#23865C","word"=>"#3965AC","ppt"=>"#D75933",_=>"#C68829"});
        bool listening=v.ListeningHold;
        StateLabel.Text=listening?"正在听…":v.Thinking?"Codex 正在回答":v.Paused?"已暂停":v.Running?v.Status:"就绪";
        StateLabel.Foreground=B(v.Paused?"#B74B28":v.Running||listening?"#16735C":"#2A313B");
        Hint.Text=interim.Length>0?interim:voice.Enabled?"正在聆听，可随时打断":"说话或输入指令";
        Mic.Background=B(voice.Enabled?"#FFAE76":"#EDECE8");
        Counter.Text=$"已核验 {v.Completed} 个动作";
        Hold.Content=v.Paused?"继续":"暂停";
        Hold.Background=B(v.Paused?"#FFCCA5":"#EFEEE9");
        Readout.Text=k=="excel"&&v.Running&&!v.Paused&&v.Goal.Contains("利润")?
            (detail.StartsWith("Excel 回读")?detail:"计算利润和利润率"):v.Paused?"等待继续，或直接说出新要求":detail;
        if(v.ApprovalId!=approve){
            approve=v.ApprovalId;
            ConfirmButton.Visibility=approve==null?Visibility.Collapsed:Visibility.Visible;
            if(v.Approval!=null)Line("确认",v.Approval);
        }
    }
    void NewDoc(object sender,RoutedEventArgs e)=>_=Connect((string)((Button)sender).Tag);
    void Example(object sender,RoutedEventArgs e)=>_=Connect("",true);
    void ChooseFile(object sender,RoutedEventArgs e){
        var f=new OpenFileDialog{Filter="Office 文档|*.xlsx;*.docx;*.pptx"};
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
    void PauseTask(object sender,RoutedEventArgs e)=>Submit(Core?.State.Paused==true?"继续":"暂停");
    void StopTask(object sender,RoutedEventArgs e)=>Cancel();
    void Cancel(){voice.Hush();rig?.Hush();Core?.Stop();detail="已停止后续操作";Refresh();}
    void Undo(object sender,RoutedEventArgs e)=>Submit("撤销");
    void Confirm(object sender,RoutedEventArgs e){try{Core?.Confirm(approve);}catch(Exception err){Line("控制",err.Message);}}
    async void Save(object sender,RoutedEventArgs e){
        if(Desk?.Document==null||Core==null||Core.State.Running||Core.Committing){Line("控制","请先停止任务并选择一份 Office 文档。");return;}
        var save=new SaveFileDialog{Filter="Office|*"+Desk.Extension,DefaultExt=Desk.Extension,FileName="Duet 副本"+Desk.Extension};
        var chosen=Desk.Document;
        if(save.ShowDialog(this)!=true)return;
        if(Desk.Document!=chosen||Core.State.Running)return;
        opening=true;
        try{await Desk.Save(save.FileName,default);Line("系统","已保存 "+Path.GetFileName(save.FileName));}
        catch(Exception exc){Line("控制",exc.Message);}
        finally{opening=false;}
    }
    void Menu(params (string label,Action act)[] things){
        ContextMenu menu=new();
        foreach(var (label,act) in things){
            var m=new MenuItem{Header=label,Padding=new Thickness(9,6,9,6)};
            m.Click+=(_,_)=>act();
            menu.Items.Add(m);
        }
        menu.IsOpen=true;
    }
    void Switch(object sender,RoutedEventArgs e){
        if(Desk==null||Core==null)return;
        var list=new List<(string,Action)>();
        if(Desk.Kind=="explorer"){
            foreach(var item in Core.State.Scene.Items.Where(x=>x.Role=="文件"&&Regex.IsMatch(x.Name,@"\.(xlsx|pptx|docx)$",RegexOptions.IgnoreCase)))
                list.Add(("打开 "+item.Name,()=>Submit("打开 "+item.Name)));
        }else if(Desk.HasFolder)list.Add(("返回资源管理器",()=>Submit("返回目录")));
        int id=0;
        foreach(var name in Desk.OpenNames){int n=++id;list.Add((n+"  "+name,()=>Submit("切换副本"+n)));}
        list.Add(("新建会话",()=>StartOther(false)));
        Menu(list.ToArray());
    }
    void StartOther(bool compact){
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
        if(compact)start.ArgumentList.Add("--classic");
        Process.Start(start)?.Dispose();
    }
    void More(object sender,RoutedEventArgs e)=>Menu(
        (model?"关闭 Codex 文字协作":"启用 Codex · 发送当前文档摘要",()=>{model=!model;Core?.ConfigureModel(model,false);Refresh();}),
        (voice.ReadAloud?"关闭朗读":"打开朗读",()=>{voice.ReadAloud=!voice.ReadAloud;voice.Hush();}),
        ("新建会话",()=>StartOther(false)),("原版面板 · 通用 CU 与后台副本",()=>StartOther(true)));
    void MoveWindow(object sender,MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed&&e.OriginalSource is not Button) DragMove();}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void CloseWindow(object sender,RoutedEventArgs e)=>Close();
}
