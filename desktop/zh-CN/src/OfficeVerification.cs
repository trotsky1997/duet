using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using BackgroundAutomation;

namespace Duet;

internal static partial class Verification
{
    static async Task Office(string mode,string path,Action<object> record)
    {
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!,"office-"+Guid.NewGuid().ToString("N"))).FullName;
        string FileAt(string name)=>Path.Combine(dir,name);
        string digest(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(FileAt(file))));
        if (mode=="--verify-office-ui")
        {
            dir=Directory.CreateDirectory(Path.Combine(dir,"项目资料")).FullName;
            var panel=new Panel("word") { Testing=true,ShowActivated=false,ShowInTaskbar=false,Topmost=false,Left=-24000,Top=-24000 };
            panel.Show();
            try
            {
                await panel.Ready.WaitAsync(TimeSpan.FromSeconds(90));
                var app=panel.Current;
                app.AllowModel=false;
                await app.Submit("第1段改成季度回顾");
                await app.Submit("追加一段：团队已完成首轮用户访谈，下一步将验证改进后的方案。");
                await app.Submit("第1段字号18");
                await Task.Delay(300);
                Screenshot(panel,Path.ChangeExtension(path,"word.png"));
                await app.AddSource("excel");
                await app.Submit("区域 A1\n月份\t收入\t成本\n四月\t160\t100\n五月\t180\t110");
                await app.Submit("B4公式=SUM(B2:B3)");
                await Task.Delay(300);
                Screenshot(panel,Path.ChangeExtension(path,"excel.png"));
                Require(app.State.Scene.Find(20).Text=="340","Excel 预览");
                await ((OfficeDesk)app.Target).Save(FileAt("收支明细.xlsx"),default);
                await app.Submit("切换副本1");
                await ((OfficeDesk)app.Target).Save(FileAt("季度回顾.docx"),default);
                await app.AddSource(dir);
                await app.Submit("选中 季度回顾.docx");
                await Task.Delay(300);
                Screenshot(panel,Path.ChangeExtension(path,"explorer.png"));
                Require(app.State.Selection?.Resolve(app.State.Scene)?.Name=="季度回顾.docx","目录选中");
                record(new {stage="office-ui",documents=((OfficeDesk)app.Target).OpenNames});
            }
            finally { panel.Close(); }
            return;
        }

        using var desk=await OfficeDesk.Open("word");
        using var runtime=new Duplex(desk,await desk.Observe(default)) { AllowModel=false,Pace=0 };
        var chat=new ConcurrentQueue<string>();
        runtime.Message+=(role,message)=>chat.Enqueue(role+" "+message);
        async Task<Scene> Run(string input)
        {
            await runtime.Submit(input).WaitAsync(TimeSpan.FromSeconds(100));
            var view=runtime.State;
            Require(!view.Running && (view.Completed>0 || view.Status.StartsWith("已选中")),input+" · "+view.Status);
            return view.Scene;
        }

        if (mode=="--verify-office-live")
        {
            string code="W"+Random.Shared.Next(10000,99999);
            var source=await Run("第1段改成"+code);
            var fixture=new Window {Content=new Image {Source=Panel.Decode(source.Png),Stretch=Stretch.Uniform},
                ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,AllowsTransparency=true,
                ResizeMode=ResizeMode.NoResize,Width=850,Height=480,Left=-18000,Top=-18000,Background=Brushes.White};
            fixture.SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(fixture).Handle)!.CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
            try
            {
                fixture.Show();
                await Task.Delay(300);
                var hwnd=new WindowInteropHelper(fixture).Handle;
                using var capture=new WindowTarget(new(hwnd,(uint)Environment.ProcessId,"临时窗口"));
                await runtime.Link(capture);
                await runtime.AddSource("excel");
                Require(runtime.State.Linked!=null,"跨应用保留窗口");
                runtime.AllowModel=true;
                var timer=Stopwatch.StartNew();
                var work=runtime.Submit("把关联窗口的 Word 预览图里第1段的 W 开头编号原样写入当前 Excel 的 B2。只写编号，别操作窗口。");
                var question=runtime.Submit("请问八加五等于多少？只回答数字。");
                await Task.WhenAll(work,question).WaitAsync(TimeSpan.FromSeconds(90));
                var cell=(await desk.Observe(default)).Find(8).Text;
                record(new {stage="codex-word-window-excel",expected=code,actual=cell,ms=timer.ElapsedMilliseconds,chat});
                Require(cell==code && chat.Any(m=>m.StartsWith("前台") && m.Contains("13")),"双工 Codex + Excel");
                await Run("切换副本1");
                await runtime.Submit("把当前 Word 文档的第一段改成「核验通过」，保留其他内容，只修改这一段。").WaitAsync(TimeSpan.FromSeconds(80));
                var paragraph=(await desk.Observe(default)).Find(1).Text;
                Require(paragraph=="核验通过" && runtime.State.Linked!=null,"真实 Codex 改 Word · "+runtime.State.Status);
                record(new {stage="codex-word",paragraph});
            }
            finally { fixture.Close(); }
            return;
        }

        await Run("第1段改成季度回顾");
        await Run("追加一段：保留这一段");
        await Run("第1段字号18");
        await Run("这段改成蓝色");
        var word=await Run("撤销");
        Require(word.Find(1).Size==18 && word.Find(2).Text=="保留这一段","Word 精确改段和撤销");
        await desk.Save(FileAt("报告.docx"),default);
        await runtime.AddSource("excel");
        await Run("区域 A1\n项目\t数量\n一月\t40\n二月\t80");
        var excel=await Run("B4公式=SUM(B2:B3)");
        Require(excel.Find(20).Text=="120" && excel.Find(20).Formula=="=SUM(B2:B3)","原生计算");
        await Run("B2改成50");
        Require(runtime.State.Scene.Find(20).Text=="130","更新公式结果");
        Require((await Run("撤销")).Find(20).Text=="120","区域撤销");
        var far=await Run("H17文本=注意纯文本");
        Require(far.Items.Any(c=>c.Name=="H17" && c.Text=="=注意纯文本" && c.Formula==null),"区域定位和纯文本");
        await Run("定位 B4");
        await runtime.Submit("A5公式=WEBSERVICE(1)");
        Require(runtime.State.Completed==0 && runtime.State.Scene.Find(25).Text=="","拒绝外部函数");
        await desk.Save(FileAt("数据.xlsx"),default);
        Require(!desk.Unsaved,"分开保存文档");
        string hashWord=digest("报告.docx"),hashExcel=digest("数据.xlsx");
        record(new {stage="native-word-excel",title=word.Find(1).Text,total=excel.Find(20).Text});

        await runtime.AddSource(dir);
        var folder=await Run("筛选 报告");
        Require(folder.Items.Length==1,"Shell 目录筛选");
        await Run("属性 报告.docx");
        var pending=runtime.Submit("复制 报告.docx 到 取消.docx");
        await Until(()=>runtime.State.Approval!=null);
        string revoked=runtime.State.ApprovalId!;
        runtime.Stop();
        await pending;
        Require(!File.Exists(FileAt("取消.docx")),"停止撤销文件操作");
        async Task Transfer(string command,bool success)
        {
            var job=runtime.Submit(command);
            await Until(()=>runtime.State.Approval!=null || !runtime.State.Running);
            Require(runtime.State.Approval!=null,command+" · "+runtime.State.Status);
            try { runtime.Confirm(revoked); throw new Exception("旧确认仍有效"); }
            catch (InvalidOperationException) { }
            runtime.Confirm(runtime.State.ApprovalId);
            await job;
            Require((runtime.State.Completed==1)==success,command+" · "+runtime.State.Status);
        }
        await Transfer("复制 报告.docx 到 复本.docx",true);
        await Transfer("复制 报告.docx 到 复本.docx",false);
        await Transfer(@"复制 报告.docx 到 ..\越界.docx",false);
        await Run("清除筛选");
        await Transfer("重命名 复本.docx 为 归档.docx",true);
        Require(digest("归档.docx")==hashWord,"Shell 复制和重命名");
        await Run("打开 报告.docx");
        Require(desk.Kind=="word" && runtime.State.Scene.Find(2).Text=="保留这一段","重开 Word");
        await Run("第1段改成修订稿");
        await desk.Save(FileAt("报告修订.docx"),default);
        await Run("返回目录");
        await Run("打开 数据.xlsx");
        Require(desk.Kind=="excel" && runtime.State.Scene.Find(20).Text=="120","重开 Excel");
        await Run("B2写入60");
        await desk.Save(FileAt("数据修订.xlsx"),default);
        Require(runtime.State.Scene.Find(20).Text=="140","只读工作簿副本计算");
        await Run("切换副本3");
        Require(desk.Kind=="word" && runtime.State.Scene.Find(1).Text=="修订稿","切回先前副本");
        Require(hashWord==digest("报告.docx") && hashExcel==digest("数据.xlsx"),"源文件保持原样");
        record(new {stage="explorer-documents",opened=desk.OpenNames,sourceHashesUnchanged=true,revoked=true});
    }
}
