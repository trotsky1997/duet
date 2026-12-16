"""Mandarin synthetic dialogue. All sentences are original, with no voice cloning."""
from pathlib import Path
import os,sys,wave
d=Path(__file__).parent.resolve()
sys.path.insert(0,str(d.parent/'soundkit'))
import numpy as np
import sherpa_onnx as onnx
m=d.parent/'kokoro-multi-lang-v1_0'
os.chdir(m)
k=onnx.OfflineTtsKokoroModelConfig(model='model.onnx',voices='voices.bin',tokens='tokens.txt',data_dir='espeak-ng-data',dict_dir='dict',lexicon='lexicon-us-en.txt,lexicon-zh.txt',lang='zh')
tts=onnx.OfflineTts(onnx.OfflineTtsConfig(model=onnx.OfflineTtsModelConfig(kokoro=k,num_threads=4,debug=False,provider="cpu"),max_num_sentences=1))
out=d/'dialogue'
out.mkdir(exist_ok=True)
def take(name,words,voice,speed):
    f=out/(str(name)+'.wav')
    if f.is_file():return
    audio=tts.generate(words, sid=voice, speed=speed)
    x=np.asarray(audio.samples)
    nz=np.flatnonzero(abs(x)>0.011*max(abs(x)))
    x=x[max(0,nz[0]-1400):nz[-1]+2150].copy()
    x[-300:]*=np.linspace(1,0,300)
    x[:200]*=np.linspace(0,1,200)
    print(f.name,round(len(x)/audio.sample_rate,3),audio.sample_rate,round(float(x.std()),3),flush=True)
    with wave.open(str(f),'wb') as w:
        w.setparams((1,2,audio.sample_rate,0,'NONE',''))
        w.writeframes((np.clip(x,-.99,.99)*32767).astype('<i2').tobytes())
if 'cast' in sys.argv:
    for voice in range(45,53):
        take('cast'+str(voice),'等一下，只看五月。' if voice<49 else '五月收入，一百八十万。',voice,1.02)
else:
    A=int(sys.argv[1])
    B=int(sys.argv[2])
    for n,(txt,who,spd) in enumerate([
        ('我来写明天的议程。',A,1.04),
        ('帮我把四月和五月的收入加起来，',A,1.06),
        ('放进汇报里。',A,1.04),
        ('好，找到收支明细了。',B,1.04),
        ('两个月，一共三百四十万。',B,1.04),
        ('我这就放进汇报里。',B,1.04),
        ('哎，等一下。',A,1.08),
        ('只看五月。',A,1.01),
        ('比四月涨了多少？',A,1.02),
        ('五月收入，一百八十万。',B,1.025),
        ('比四月增长了百分之十二点五。',B,1.03),
        ('好，把涨幅放大一点。',A,1.01),
        ('这样呢？',B,0.98),
        ('对，就这样。',A,1.0),
    ]):take(str(who)+'_'+str(n),txt,who,spd)
