using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Speech.Synthesis;

namespace Duet;

internal sealed class Voice : IDisposable
{
    internal const float MinimumConfidence = .40f;
    SpeechRecognitionEngine? engine;
    SpeechSynthesizer? output;
    int speaking;
    public bool Enabled => engine != null;
    public bool ReadAloud { get; set; }
    public event Action? Onset;
    public event Action? Rejected;
    public event Action<string>? Failure;
    public event Action<string>? Heard;
    public event Action<string>? Partial;

    public static SpeechRecognitionEngine CreateRecognizer(bool dictation)
    {
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        var requested=CultureInfo.GetCultureInfo(I18n.Locale);
        var recognizer = installed.FirstOrDefault(r => r.Culture.Name == requested.Name) ??
            installed.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == requested.TwoLetterISOLanguageName) ??
            throw new InvalidOperationException(I18n.T("Logic.RecognizerMissing"));
        var speech = new SpeechRecognitionEngine(recognizer);
        var commands = new GrammarBuilder { Culture = recognizer.Culture };
        string[] phrases = recognizer.Culture.TwoLetterISOLanguageName == "zh"
            ? ["暂停","停一下","等一下","继续","停止","取消任务","上一页","下一页","标题放大","撤销","进度"]
            : ["pause","resume","stop","status","undo"];
        commands.Append(new Choices(phrases));
        speech.LoadGrammar(new Grammar(commands) { Priority = 3 });
        var language=new GrammarBuilder{Culture=recognizer.Culture};
        if (I18n.IsEnglish)
        {
            language.Append(new Choices("open the income statement","open the monthly review",
                "find the profit for each month","hold on","how much did revenue grow from April to May",
                "wait a second","hold on a second","pause for a second","pause there","stop for a moment",
                "calculate monthly profit","calculate the profit for each month","calculate profit for every month",
                "calculate the profit for every month","work out the profit for each month",
                "put the May results on a slide","add the May results to the presentation","show the May results in PowerPoint",
                "put the May numbers in the deck","add the May numbers to the deck","send the May results to PowerPoint",
                "make the percentage bigger","enlarge the percentage","make that percentage bigger","make the number bigger",
                "only calculate May's profit","put May's numbers in the deck","make the growth rate bigger"));
        }
        else
        {
            string[] months=["一月","二月","三月","四月","五月","六月","七月","八月","九月","十月","十一月","十二月"];
            var common=new System.Collections.Generic.List<string>{
                "帮我算一下每个月的利润","计算每个月的利润","计算各月利润","把标题放大一点","把标题改成蓝色","把标题改成绿色",
                "打开收支明细","打开月度简报","返回目录","回到资源管理器","把涨幅放大一点","先停一下","继续吧","收入最高的是哪个月","哪个月的收入最高"};
            foreach(var m in months){
                common.Add($"只算{m}的利润");
                common.Add($"计算{m}的利润");
                common.Add($"把{m}的结果写进简报");
                common.Add($"{m}的收入是多少");
                common.Add($"{m}的利润是多少");
                foreach(var n in months) if(m!=n) common.Add($"{m}的收入比{n}多了多少");
            }
            language.Append(new Choices(common.ToArray()));
        }
        speech.LoadGrammar(new Grammar(language){Priority=2});
        if (dictation)
        {
            try { speech.LoadGrammar(new DictationGrammar()); }
            catch (InvalidOperationException) { }
        }
        speech.EndSilenceTimeout = TimeSpan.FromMilliseconds(300);
        speech.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(650);
        return speech;
    }

    void Detected()
    {
        if (Interlocked.Exchange(ref speaking,1) == 0)
        {
            Onset?.Invoke();
            Hush();
        }
    }

    public void Start(Stream? input = null,bool dictation=true)
    {
        if (engine != null) return;
        var listen = CreateRecognizer(dictation);
        try
        {
            listen.SpeechDetected += (s,_) => { if (s == engine) Detected(); };
            listen.AudioStateChanged += (s,e) => { if (s == engine && e.AudioState == AudioState.Speech) Detected(); };
            listen.SpeechHypothesized += (s,e) => { if (s == engine) Partial?.Invoke(e.Result.Text); };
            listen.SpeechRecognized += (s,e) =>
            {
                if (s != engine) return;
                Interlocked.Exchange(ref speaking,0);
                string text = e.Result.Text.Trim();
                if (e.Result.Confidence < MinimumConfidence || text.Length == 0) Rejected?.Invoke();
                else Heard?.Invoke(text);
            };
            listen.SpeechRecognitionRejected += (s,_) =>
            {
                if (s == engine && Interlocked.Exchange(ref speaking,0) == 1) Rejected?.Invoke();
            };
            listen.RecognizeCompleted += (s,e) =>
            {
                if (s != engine || e.Error == null) return;
                Failure?.Invoke(e.Error.ToString());
                Stop();
                Rejected?.Invoke();
            };
            if(input==null)listen.SetInputToDefaultAudioDevice();
            else listen.SetInputToAudioStream(input,CallAudio.Format);
            engine = listen;
            listen.RecognizeAsync(RecognizeMode.Multiple);
        }
        catch { engine = null; listen.Dispose(); throw; }
    }

    public void Stop()
    {
        var active = Interlocked.Exchange(ref engine,null);
        if (active == null) return;
        active.RecognizeAsyncCancel();
        active.Dispose();
        if (Interlocked.Exchange(ref speaking,0) == 1) Rejected?.Invoke();
    }
    public static SpeechSynthesizer Synth()
    {
        var speech = new SpeechSynthesizer();
        try
        {
            var requested=CultureInfo.GetCultureInfo(I18n.Locale);
            var voice = speech.GetInstalledVoices()
                .Where(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == requested.TwoLetterISOLanguageName)
                .OrderByDescending(v => v.VoiceInfo.Culture.Name == requested.Name)
                .ThenByDescending(v => I18n.IsEnglish && v.VoiceInfo.Name.Contains("Zira"))
                .FirstOrDefault() ?? throw new InvalidOperationException(I18n.T("Logic.SynthMissing"));
            speech.SelectVoice(voice.VoiceInfo.Name);
            return speech;
        }
        catch { speech.Dispose(); throw; }
    }
    internal static string Spoken(string message)
    {
        var text=message.Replace("**","");
        return I18n.IsEnglish ? text.Replace("’","'") :
            System.Text.RegularExpressions.Regex.Replace(text,@"(\d+(?:\.\d+)?)\s*%","百分之$1");
    }

    public void Speak(string message)
    {
        if (!ReadAloud || Volatile.Read(ref speaking) == 1 || message.Length == 0) return;
        try
        {
            output ??= Synth();
            output.SpeakAsyncCancelAll();
            output.SpeakAsync(Spoken(message));
        }
        catch(InvalidOperationException ex) when(Failure!=null)
        {
            ReadAloud=false;
            Failure.Invoke(ex.Message);
        }
    }
    public void Hush() { try { output?.SpeakAsyncCancelAll(); } catch (ObjectDisposedException) { } }
    public void Dispose() { Stop(); Hush(); output?.Dispose(); }
}

// Observe only the escape key. This never consumes keyboard messages intended for other apps.
internal sealed class EmergencyStop : IDisposable
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    readonly Timer timer;
    bool down;
    long first = -2000;
    public EmergencyStop(Action stop)
    {
        timer = new Timer(_ => { if (Edge((GetAsyncKeyState(0x1B) & 0x8000) != 0,Environment.TickCount64)) stop(); },
            null,0,12);
    }
    internal bool Edge(bool pressed,long now)
    {
        if (down == pressed) return false;
        down = pressed;
        if (!pressed) return false;
        bool hit = now - first <= 1000;
        first = hit ? -2000 : now;
        return hit;
    }
    public void Dispose() => timer.Dispose();
}
