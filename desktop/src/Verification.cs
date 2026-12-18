using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using BackgroundAutomation;

namespace Duet;

internal static partial class Verification
{
    static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(I18n.T("Logic.CheckFailed",label));
    }

    // The grammar, waveform format and threshold are the same as for a live take.
    // Preserve the original 16 kHz samples, with one second of silence between clips.
    static async Task VerifyConversation(string report)
    {
        string[] expected=I18n.IsEnglish
            ? ["open the income statement","calculate the profit for each month","hold on a second",
               "how much did revenue grow from April to May","only calculate May's profit",
               "add the May numbers to the deck","make the growth rate bigger"]
            : ["打开收支明细","帮我算一下每个月的利润","等一下","五月的收入比四月多了多少",
               "只算五月的利润","把五月的结果写进简报","把涨幅放大一点"];
        string dir=Path.Combine(Path.GetDirectoryName(report)!,"caller");
        using var pcm=new MemoryStream();
        byte[] silence=new byte[CallAudio.Format.AverageBytesPerSecond];
        var ranges=new List<(double start,double end)>();
        for(int i=0;i<expected.Length;i++)
        {
            pcm.Write(silence);
            double start=(double)pcm.Position/silence.Length;
            pcm.Write(CallAudio.ReadCaller(Path.Combine(dir,$"{i:00}.wav")));
            ranges.Add((start,(double)pcm.Position/silence.Length));
        }
        pcm.Write(silence);
        pcm.Write(silence);
        pcm.Position=0;
        using var engine=Voice.CreateRecognizer(false);
        var results=new List<(double start,string text,float confidence)>();
        var complete=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.SpeechRecognized+=(_,e)=>results.Add((e.Result.Audio.AudioPosition.TotalSeconds,e.Result.Text,e.Result.Confidence));
        engine.RecognizeCompleted+=(_,e)=>{
            if(e.Error!=null)complete.TrySetException(e.Error);
            else if(e.Cancelled)complete.TrySetCanceled();
            else complete.TrySetResult();
        };
        engine.SetInputToAudioStream(pcm,CallAudio.Format);
        engine.RecognizeAsync(System.Speech.Recognition.RecognizeMode.Multiple);
        await complete.Task.WaitAsync(TimeSpan.FromSeconds(45));
        var clips=results.Select((r,i)=>new {index=i, r.start, r.text, r.confidence}).ToArray();
        for(int i=0;i<expected.Length;i++)
        {
            Require(i<clips.Length,$"{i:00}.wav: {expected[i]}");
            var clip=clips[i];
            Require(clip.start>=ranges[i].start-.25 && clip.start<=ranges[i].end &&
                clip.confidence>=Voice.MinimumConfidence &&
                clip.text.Equals(expected[i],StringComparison.OrdinalIgnoreCase),
                $"{i:00}.wav: {expected[i]} / {clip.text} ({clip.confidence:F3})");
        }
        Require(clips.Length==expected.Length,"7 utterances");
        Require(Commands.Control(clips[2].text)=="pause","02.wav -> pause");
        File.WriteAllText(report,JsonSerializer.Serialize(new {
            locale=I18n.Locale, recognizer=engine.RecognizerInfo.Culture.Name,
            threshold=Voice.MinimumConfidence, pause=Commands.Control(clips[2].text), clips
        }));
    }

    public static async Task Run(string mode, string path)
    {
        path = Path.GetFullPath(path);
        if(mode=="--verify-conversation")
        {
            await VerifyConversation(path);
            return;
        }
        if(mode=="--verify-line")
        {
            using var engine=Voice.CreateRecognizer(false);
            using var log=new StreamWriter(path,false);
            string dir=Path.GetDirectoryName(path)!;
            foreach(var file in Directory.GetFiles(Path.Combine(dir,"caller"),"*.wav").OrderBy(f=>f))
            {
                engine.SetInputToWaveFile(file);
                var voice=engine.Recognize();
                log.WriteLine($"{Path.GetFileName(file)} {voice?.Text} {voice?.Confidence}");
            }
            return;
        }
        var entries = new List<object>();
        void Record(object value)
        {
            entries.Add(value);
            File.WriteAllText(path,JsonSerializer.Serialize(entries,new JsonSerializerOptions { WriteIndented = true }));
        }
        if (mode=="--verify-monthly")
        {
            await VerifyMonthly(path,Record);
            return;
        }
        if (mode is "--verify-office" or "--verify-office-live" or "--verify-office-ui")
        {
            await Office(mode,path,Record);
            return;
        }
        var time = Stopwatch.StartNew();
        using var deck = await Workspace.Open();
        var initial = await deck.Observe(default);
        Record(new { stage = deck.Kind, ms = time.ElapsedMilliseconds, initial.Width, initial.Height, initial.Items });
        if (mode is "--verify-hybrid" or "--verify-hybrid-live" or "--verify-hybrid-flow" or "--verify-hybrid-ui")
        {
            await Hybrid(mode,path,deck,initial,Record);
            return;
        }
        if (mode == "--verify-model")
        {
            using var brains = new Brains();
            var start = time.ElapsedMilliseconds;
            var front = Task.Run(() => brains.Converse("只聊天。用户问：天空为什么是蓝色？只回答一句中文。",null,default));
            var back = Task.Run(() => brains.PlanNext("目标是 ppt。把第一项标题改为「远山」，其余保持原样。" +
                JsonSerializer.Serialize(initial.Describe()),initial.Png,default));
            await Task.WhenAll(front,back);
            var intent = await front;
            var plan = await back;
            Record(new { stage = "parallel-models", ms = time.ElapsedMilliseconds - start, intent,plan });
            Require(intent.Mode == "talk" && plan.Actions is [{ Kind:"text", Id:1, Value:"远山" }],"并发模型结果");
            var result = await deck.Apply(plan.Actions[0], initial, default);
            Require(result.State.Find(1).Text == "远山","模型改稿回读");
            Record(new { stage = "model-verified" });
            return;
        }
        if (mode == "--verify-ppt")
        {
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid().ToString("N"))).FullName;
            string source = Path.Combine(folder,"source.pptx"), copy = Path.Combine(folder,"result.pptx");
            using (var ppt = await Workspace.Open()) await ppt.Save(source,default);
            byte[] hash = SHA256.HashData(File.ReadAllBytes(source));
            var foreground = Native.GetForegroundWindow();
            using (var ppt = await Workspace.Open(source))
            {
                var page = await ppt.Observe(default);
                Require(page.Items.Length == 2 && page.Png.Length > 100,"PPT 预览");
                foreach (var action in new Act[]{new("text",1,"未来的工作空间"),new("color",1,"#3A589B"),
                    new("size",1,X:40),new("move",1,X:26,Y:48),new("scale",1,X:80),new("undo")})
                {
                    var next = await ppt.Apply(action,page,default);
                    Require(next.Verified && page.Stamp != next.State.Stamp,"PowerPoint " + action.Label);
                    page = next.State;
                    Record(new { action.Label, ms = time.ElapsedMilliseconds, item = page.Items[0] });
                }
                await ppt.Save(copy,default);
                try { await ppt.Save(source,default); throw new Exception("允许了覆盖"); }
                catch (InvalidOperationException) { }
            }
            using (var ppt = await Workspace.Open(copy))
            {
                var page = await ppt.Observe(default);
                Require(page.Items[0].Text == "未来的工作空间" && page.Items[0].Size == 40 &&
                    page.Items[0].Color == "#3A589B" && page.Items[0].X == 26,"重新打开副本");
            }
            Require(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))),"源文件保护");
            Record(new { stage = "ppt-verified", foregroundPreserved = foreground == Native.GetForegroundWindow() });
            return;
        }
        await VerifySession(mode,path,deck,Record);
    }

    private static partial Task VerifySession(string mode,string path,Workspace deck,Action<object> record);
}
