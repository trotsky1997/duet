using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Speech.Synthesis;

namespace Duet;

internal sealed class Voice : IDisposable
{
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
        var recognizer = installed.FirstOrDefault(r => r.Culture.Name == "en-US") ??
            installed.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == "en") ??
            installed.FirstOrDefault() ?? throw new InvalidOperationException("请先在 Windows 安装语音识别语言包。");
        var speech = new SpeechRecognitionEngine(recognizer);
        var commands = new GrammarBuilder { Culture = recognizer.Culture };
        string[] phrases = recognizer.Culture.TwoLetterISOLanguageName == "zh"
            ? ["暂停","停一下","等一下","继续","停止","取消任务","上一页","下一页","标题放大","撤销","进度"]
            : ["pause","resume","stop","status","undo"];
        commands.Append(new Choices(phrases));
        speech.LoadGrammar(new Grammar(commands) { Priority = 3 });
        var requests=new GrammarBuilder{Culture=recognizer.Culture};
        requests.Append(new Choices("open the income statement","open the monthly review",
            "find the profit for each month","hold on","how much did revenue grow from April to May",
            "wait a second","hold on a second","pause for a second","pause there","stop for a moment",
            "calculate monthly profit","calculate the profit for each month","calculate profit for every month",
            "calculate the profit for every month","work out the profit for each month",
            "put the May results on a slide","add the May results to the presentation","show the May results in PowerPoint",
            "put the May numbers in the deck","add the May numbers to the deck","send the May results to PowerPoint",
            "make the percentage bigger","enlarge the percentage","make that percentage bigger","make the number bigger",
            "only calculate May's profit","put May's numbers in the deck","make the growth rate bigger"));
        speech.LoadGrammar(new Grammar(requests){Priority=2});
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
                if (e.Result.Confidence < 0.40f || text.Length == 0) Rejected?.Invoke();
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
            else listen.SetInputToAudioStream(input,new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,
                System.Speech.AudioFormat.AudioBitsPerSample.Sixteen,System.Speech.AudioFormat.AudioChannel.Mono));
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
        var voice = speech.GetInstalledVoices().Where(v => v.Enabled && v.VoiceInfo.Culture.Name == "en-US").OrderByDescending(v=>v.VoiceInfo.Name.Contains("Zira")).FirstOrDefault();
        if (voice != null) speech.SelectVoice(voice.VoiceInfo.Name);
        return speech;
    }
    public void Speak(string message)
    {
        if (!ReadAloud || Volatile.Read(ref speaking) == 1 || message.Length == 0) return;
        output ??= Synth();
        output.SpeakAsyncCancelAll();
        output.SpeakAsync(message);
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
