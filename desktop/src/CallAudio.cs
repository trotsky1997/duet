using System.Diagnostics;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Text.Json;
namespace Duet;

// Real-time 16 kHz test line. The caller can only supply audio, never text to the
// controller. The outgoing live TTS is tapped before the system audio mixer.
internal sealed class CallAudio(string dir) : Stream,ILiveInput
{
    internal readonly Stopwatch Time=new();
    readonly object gate=new();
    internal static readonly SpeechAudioFormatInfo Format=new(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono);
    byte[]? utterance;
    long offset,sourceStart,until;
    int id;
    bool rendering;
    volatile bool eof;
    SpeechSynthesizer? synth;
    public Stream Microphone=>this;
    public long Milliseconds=>Time.ElapsedMilliseconds;
    public bool Speaking {get{lock(gate)return rendering || until>Milliseconds;}}
    public void Log(string kind,string value)
    {
        lock(gate)File.AppendAllText(Path.Combine(dir,"events.jsonl"),
            JsonSerializer.Serialize(new{ms=Milliseconds,kind,value},Wire.Json)+"\n",Wire.Utf8);
    }
    public void Start(){
        synth=Voice.Synth();synth.Rate=I18n.IsEnglish ? 1 : 2;
        Time.Start();Log("tts-engine",synth.Voice.Name);
    }
    public void Say(string text){
        Hush();
        int ticket=Interlocked.Increment(ref id);
        lock(gate)rendering=true;
        _=Task.Run(()=>{
            try{
                string spoken=Voice.Spoken(text);
                using var memory=new MemoryStream();
                lock(synth!){
                    synth.SetOutputToAudioStream(memory,Format);
                    synth.Speak(spoken);
                    synth.SetOutputToNull();
                }
                lock(gate){
                    if(ticket!=id||eof)return;
                    string clip="reply-"+ticket+".pcm";
                    File.WriteAllBytes(Path.Combine(dir,clip),memory.ToArray());
                    until=Milliseconds+memory.Length/32;Log("output",clip);
                }
            }catch(Exception e){Log("synth-error",e.Message);}
            finally{lock(gate)if(ticket==id)rendering=false;}
        });
    }
    public void Hush(){
        lock(gate){
            Interlocked.Increment(ref id);
            if(until>Milliseconds||rendering)Log("cut","speech interrupted");
            rendering=false;until=0;
        }
    }
    internal static byte[] ReadCaller(string path){
        byte[] input=File.ReadAllBytes(path);
        if(input.Length<=44 || input.Length%2!=0 || Encoding.ASCII.GetString(input,0,4)!="RIFF" ||
            Encoding.ASCII.GetString(input,8,8)!="WAVEfmt " || BitConverter.ToInt32(input,16)!=16 ||
            BitConverter.ToInt16(input,20)!=1 || BitConverter.ToInt16(input,22)!=1 ||
            BitConverter.ToInt32(input,24)!=16000 || BitConverter.ToInt16(input,34)!=16 ||
            Encoding.ASCII.GetString(input,36,4)!="data" || BitConverter.ToInt32(input,40)!=input.Length-44)
            throw new InvalidDataException(I18n.T("Logic.NeedPcm"));
        return input[44..];
    }
    public void Play(int index){
        var path=Path.Combine(dir,"caller",index.ToString("00")+".wav");
        byte[] samples=ReadCaller(path);
        lock(gate){
            utterance=samples;sourceStart=Math.Max(offset,Milliseconds*32);
            Log("input","caller/"+Path.GetFileName(path));
        }
    }
    public override int Read(byte[] buffer,int start,int count){
        if(eof||count<=0)return 0;
        int n=count;
        if(offset==0)Log("chunk",count.ToString());
        while(!eof&&Time.ElapsedMilliseconds*32<offset+n)Thread.Sleep(3);
        if(eof)return 0;
        lock(gate){
            Array.Clear(buffer,start,n);
            if(utterance!=null){
                long from=Math.Max(sourceStart,offset),to=Math.Min(sourceStart+utterance.Length,offset+n);
                if(to>from)Array.Copy(utterance,from-sourceStart,buffer,start+from-offset,to-from);
            }
            offset+=n;
        }
        return n;
    }
    internal void End(){eof=true;Hush();}
    protected override void Dispose(bool disposing){
        End();
        if(disposing && synth!=null)lock(synth)synth.Dispose();
        base.Dispose(disposing);
    }
    public override bool CanRead=>true;
    public override bool CanWrite=>false;
    public override bool CanSeek=>true;
    public override long Length=>32000*240;
    public override long Position{get=>offset;set=>Seek(value,SeekOrigin.Begin);}
    public override void Flush(){}
    public override long Seek(long a,SeekOrigin b){
        lock(gate){
            long next=(b==SeekOrigin.Current?offset:b==SeekOrigin.End?Length:0)+a;
            if(next<0||next>Length)throw new IOException("Invalid sample position.");
            return offset=next;
        }
    }
    public override void SetLength(long n)=>throw new NotSupportedException();
    public override void Write(byte[] b,int start,int count)=>throw new NotSupportedException();
}
