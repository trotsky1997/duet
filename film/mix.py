"""Compose stereo instrumental, SFX and Mandarin dub. Fixed 120 BPM, no external music."""
from pathlib import Path
import sys, json
d=Path(__file__).resolve().parent
sys.path.insert(0,str(d.parent/'soundkit'))
import numpy as np
import scipy.signal as fx
from scipy.io import wavfile
sr=48000
fps=30
N=36*sr
rng=np.random.default_rng(523)
times=np.arange(N)/sr
music,foley,vocals=[np.zeros((N,2)) for _ in range(3)]
P=2*np.pi
def s(t):return np.sin(P*t)
def T(sec):return np.arange(round(sec*sr))/sr
def ramp(t,a,b):
    v=np.clip((t-a)/(b-a),0,1)
    return v*v*(3-2*v)
def put(bus,at,x,gain=1,pan=0):
    pos=int(round(at*sr))
    end=min(N,pos+len(x))
    if end<=pos or pos<0:return
    bus[pos:end]+=x[:end-pos,np.newaxis]*(gain*np.array([(1-pan)**.5,(1+pan)**.5]))
def flt(x,hz,kind):return fx.sosfilt(fx.butter(2,hz,kind,fs=sr,output='sos'),x)
def filt(x,lo,hi):return flt(flt(x,lo,'highpass'),hi,'lowpass')
def noise(t):return rng.normal(0,1,len(t))
def pitch(key):return 440*2**((key-69)/12)
def tone(at,key,gain,pan=0,decay=.36,mode='keys',bus=music):
    t=T(decay*5.5)
    k=t*pitch(key)
    if mode=='keys':
        x=(s(k+.092*s(2*k+.008)*np.exp(-9*t))+.22*s(2.003*k+.07)*np.exp(-4*t)+.11*s(3*k)*np.exp(-10*t)+.13*s(.998*k))
        x+=.015*filt(noise(t),310,5000)*np.exp(-28*t)
        a=.006
    elif mode=='bass':
        x=s(k)+.21*s(k*2+.04)+.12*s(k*3)*np.exp(-t*5)
        a=.026
    elif mode=='spark':
        x=.86*s(k)+.34*s(2.006*k)*np.exp(-t*2)+.18*s(3.93*k)*np.exp(-14*t)
        a=.004
    else:
        x=.48*s(k)+.29*s(1.004*k+.16)+.32*s(.996*k)+.08*s(2.006*k)
        a=.27
    put(bus,at,x*ramp(t,0,a)*np.exp(-t/decay)*ramp(t,t[-1],t[-1]-.06),gain,pan)
def hit(at,kind,vol,pan=0,bus=music):
    t=T(.35)
    n=noise(t)
    if kind=='kick':
        y=(s(t*52+2.45*(1-np.exp(-t*43)))+.16*s(t*104+4*(1-np.exp(-t*44))))*np.exp(-t*16)+.035*n*np.exp(-t*300)
    elif kind=='rim':
        y=(.45*s(425*t)+.4*s(903*t)+.34*s(251*t))*np.exp(-t*69)+.61*filt(n,1600,7100)*np.exp(-t*36)
    elif kind=='hat':
        y=filt(n,6200,13500)*np.exp(-t*58)
    elif kind=='key':
        r=rng.uniform(.83,1.23)
        y=(filt(n,350,4200)+.17*s(530*r*t)+.16*s(284*r*t))*np.exp(-t*92)
        y+=np.roll(filt(n,900,5100)*np.exp(-t*151),int(.034*sr))*.42
    else:
        y=(s(t*470+6.5*(1-np.exp(-32*t)))+.26*s(t*950))*np.exp(-t*41)
    put(bus,at,y*ramp(t,0,.001),vol,pan)
def swipe(at,pan=0,amp=.06,dur=.48):
    t=T(dur)
    v=t/dur
    src=filt(noise(t),220,2400)
    x=src*np.sin(v*np.pi)**3+.033*s(140*t+530*t*t)*np.sin(v*np.pi)**5
    put(foley,at,x,amp,pan)
def guitar(at,keys,amp=.018,delay=.025,decay=.42,mode='keys'):
    for i,k in enumerate(keys):tone(at+i*delay,k,amp,(i-1.5)*.33,decay,mode)
# A warm electric piano loop and a brighter variation after the interruption.
prog=[
 (38,[57,61,64,66],[76,81,78,73]),(33,[56,59,61,64],[71,76,73,69]),
 (35,[54,57,61,62],[73,78,81,76]),(30,[52,57,61,64],[69,73,76,73]),
 (31,[54,57,59,62],[74,78,81,78]),(38,[54,57,61,64],[76,73,69,66]),
 (33,[55,59,61,64],[71,73,76,81]),(33,[57,59,62,64],[74,73,71,69])]
for j,at in enumerate([0,2,4,6,8,10,12,16,18,20,22,24,26,28,30]):
    i=j if j<7 else [7,4,1,2,5,4,0,1][j-7]
    bass,notes,mel=prog[i]
    guitar(at,notes,.024,.022,.66,'pad')
    guitar(at,notes,.019,.013,.35)
    guitar(at+1.26,notes[1:]+[notes[0]+12],.012,.01,.23)
    if j!=7:
        tone(at,bass,.063,0,.62,'bass')
        tone(at+1.25,bass+12,.033,.05,.25,'bass')
    for h,(tick,ix) in enumerate([(.012,0),(.36,1),(.754,2),(1.5,3),(1.762,1)]):
        if (j==7 and h<3) or (i%2 and h==1):continue
        a=.038 if j==0 or j>=13 else .019
        tone(at+tick,mel[ix],a*(.68 if h%2 else 1),(-1)**h*.38,.235,'spark' if j%2==0 else 'keys')
        tone(at+tick+.37,mel[ix],a*.17,(-1)**(h+1)*.55,.22,'keys')
    if j==0 or j==7:continue
    for v in range(4):
        off=at+.5*v
        if v%2==0:hit(off,'kick',.106)
        if v==3 and j%2==0:hit(off+.247,'kick',.059)
        if v%2:hit(off+.009,'rim',.061,-.12)
        hit(off+.259,'hat',.039,.31)
        if j>2:
            hit(off+.012,'hat',.017,-.26)
            if (j+v)%3==0:hit(off+.396,'hat',.016,-.32)
# Two responding pitches and four closing notes match the four bars of the logomark.
for a,n in [(0,78),(.125,81),(.5,85),(.747,88),(31.99,74),(32.16,81),(32.34,85),(32.53,90)]:
    tone(a,n,.043,.25 if n%2 else -.25,.57,'spark')
guitar(32,[50,57,61,64,66],.03,.026,1.25)
guitar(32.05,[54,57,61,64],.036,.017,1.35,'pad')
tone(32,38,.085,0,1.1,'bass')
# Real interruption: cut speech mid-sentence and pull the rhythm to silence.
music*=((1-ramp(times,13.52,13.62))+ramp(times,15.91,16.5))[:,None]
for at,pan,dur in [(.17,.2,.4),(1.49,-.3,.65),(3.81,.3,.57),(7.8,.26,.51),(9.56,.1,.48),(12.48,.18,.69),(15.85,.22,.57),(17.66,-.32,.51),(20.04,.22,.44),(22.47,.32,.78),(25.08,.1,.65),(28.63,-.3,.71),(31.25,.19,.85)]:
    swipe(at,pan,.024,dur)
for a in [2.38,2.55,2.75,2.86,3.12,3.25,3.37,3.65,4.82,5.04,5.14,5.35,5.54,5.9,6.14,6.24,6.47,6.78,7.12,7.39,8.51,8.7,8.87,9.15,10.56,11.1,11.22,11.5,29.83,30.02,30.14,30.31,30.47,30.72,30.95]:
    hit(a,'key',rng.uniform(.058,.11),-.47,foley)
for a in [.51,.76,4.38,7.74,8.04,9.94,11.62,13.59,16.03,18.84,21.63,22.91,24.79,25.55,29.48,31.59]:
    hit(a,'pop',.077,.24,foley)
    hit(a,'key',.095,.4,foley)
for a,keys in [(11.65,[73,76]),(15.97,[74]),(18.75,[78,81]),(21.62,[76,81]),(25.47,[74,78,81,86]),(28.98,[81,85])]:
    guitar(a,keys,.034,.095,.26,'spark')
hit(13.55,'kick',.152,0,foley)
hit(13.565,'rim',.11,.2,foley)
# Short tap in the room, followed by a beat of air.
swipe(13.39,.14,.119,.21)
speech=[
 (2.08,'我来写明天的议程。'),
 (3.98,'帮我把四月和五月的收入加起来，'),
 (6.43,'放进汇报里。'),
 (8.03,'好，找到收支明细了。'),
 (10.25,'两个月，一共 340 万。'),
 (12.71,'我这就放……'),
 (13.51,'哎，等一下。'),
 (14.97,'只看五月。'),
 (16.42,'比四月涨了多少？'),
 (18.32,'五月收入 180 万。'),
 (20.41,'比四月增长了 12.5%。'),
 (23.46,'好，把涨幅放大一点。'),
 (26.34,'这样呢？'),
 (27.68,'对，就这样。')]
cues=[]
ducker=np.zeros(N)
for idx,(at,words) in enumerate(speech):
    isagent=idx in (3,4,5,9,10,12)
    rate,x=wavfile.read(d/'dialogue'/('%s_%s.wav'%(49 if isagent else 47,idx)))
    x=fx.resample_poly(x.astype(float)/32768,2,1)
    if idx==5:
        x=x[:int(.84*sr)]
        x[-1800:]*=np.linspace(1,0,1800)
    x=flt(x,89,'highpass')
    x=x+.09*filt(x,1600,4800)
    x=.64*np.tanh(x*.175/(.64*x.std()))
    put(vocals,at,x,1,.048 if isagent else -.048)
    end=at+len(x)/sr
    ducker=np.maximum(ducker,ramp(times,at-.18,at)*ramp(times,end+.31,end))
    cues.append(dict(startMs=round((at-.066)*1000),endMs=round(min(end+.22,speech[idx+1][0]-.11 if idx<13 else 29.26)*1000),timestampMs=None,confidence=None,text=words,who="Duet" if isagent else "你"))
def room(bus,wet):
    b=bus.copy()
    for channel in range(2):
        t=T(.96)
        ir=noise(t)*ramp(t,.032,.082)*np.exp(-t*6.8)
        ir=flt(ir,4600,'lowpass')
        ir/=np.sqrt((ir*ir).sum())
        b[:,channel]+=wet*fx.fftconvolve(bus[:,channel],ir)[:N]
    return b
music=room(music,.17)*(1-.41*ducker[:,None])
foley=room(foley,.085)
vocals=room(vocals,.041)
master=music*1.135+foley*.88+vocals*.942
master*=ramp(times,35.91,34.46)[:,None]
master=.92*np.tanh(1.21*master)
def export(path,x):wavfile.write(str(path),sr,(np.clip(x,-.999,.999)*32767).astype('int16'))
for name,bus in [('music',music),('fx',foley),('voices',vocals)]:
    export(d/'dialogue'/(name+'.wav'),bus)
export(d/'public/mix.wav',master)
amp=(vocals.mean(axis=1).reshape(-1,sr//fps)**2).mean(axis=1)**.5
amp=np.convolve(np.clip(amp*5.1,0,1),[.19,.62,.19],'same')
(d/'src/voice.json').write_text(json.dumps(dict(cues=cues,amp=amp.round(3).tolist()),ensure_ascii=False),encoding='utf-8')
def sm(ms):
    return '00:00:%02d,%03d'%(ms//1000,ms%1000)
(d/'Duet.zh.srt').write_text('\n'.join('%d\n%s --> %s\n%s\n'%(i+1,sm(c['startMs']),sm(c['endMs']),c['text']) for i,c in enumerate(cues)),encoding='utf-8-sig')
print("Peak, RMS",np.abs(master).max(),np.std(master))
