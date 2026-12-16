import React from "react";
import {AbsoluteFill, Audio, Composition, staticFile, spring, useCurrentFrame, useVideoConfig} from "remotion";
import {Wallpaper, Wordmark, ink, mid, type, face, ease} from "../Design";

const Signoff: React.FC<{english:boolean}> = ({english}) => {
  const frame=useCurrentFrame();
  const {fps}=useVideoConfig();
  const t=frame/fps;
  const logo=spring({frame:frame-2,fps,config:{damping:14,stiffness:181,mass:.93}});
  const copy=spring({frame:frame-23,fps,config:{damping:18,stiffness:193}});
  const release=spring({frame:frame-86,fps,config:{damping:15,stiffness:218,mass:.86}});
  const pos=ease(t,1.21,1.73);
  const fontFamily=english?face:type;
  return <AbsoluteFill style={{fontFamily:face,color:ink}}>
    <Wallpaper t={t+0.3}/>
    <div style={{position:"absolute",top:335,width:1920,height:250,...mid,
      transform:"translateY("+(74*(1-logo)-51*pos)+"px) scale("+(.66+.34*logo)+")",opacity:ease(t,.025,.205)}}>
      <Wordmark size={217} t={t}/>
    </div>
    <div style={{position:'absolute',width:1920,...mid,top:637,fontSize:english?54:58,fontWeight:english?600:555,
      fontFamily,letterSpacing:english?-1.35:1.3,lineHeight:1.3,opacity:ease(t,.36,.61),
      transform:"translateY("+(27*(1-copy)-51*pos)+"px)"}}>
      {english?"Jump in anytime. Your mouse stays yours.":"随时插话，鼠标还是你的。"}
    </div>
    <div style={{position:'absolute',width:1920,...mid,top:755,opacity:ease(t,1.428,1.607),
      transform:"translateY("+(24*(1-release))+"px) scale("+(.74+.26*release)+")"}}>
      <div style={{fontFamily,fontSize:english?43:44,lineHeight:1.25,fontWeight:650,letterSpacing:english?-.75:3,
        color:'#fffaf1',backgroundColor:ink,borderRadius:60,padding:english?'17px 46px 22px 40px':'18px 38px 20px 37px',
        ...mid,flexDirection:'row',gap:21,boxShadow:"0 14px 33px -13px #3d190d51"}}>
        <div style={{display:'flex',alignItems:'center',gap:5,marginTop:4}}>
          {[17,35,26,15].map((h,i)=><span key={i} style={{height:h,width:7,borderRadius:7,backgroundColor:i<2?'#ffb582':'#fffaf1'}}/>)}
        </div>
        {english?"Opensource soon":"马上开源"}
      </div>
    </div>
    <Audio src={staticFile("soundmark.wav")}/>
  </AbsoluteFill>;
};
export const Endings=()=> <>
  <Composition id="DuetEndZh" width={1920} height={1080} fps={60} durationInFrames={214} component={Signoff} defaultProps={{english:false}}/>
  <Composition id="DuetEndEn" width={1920} height={1080} fps={60} durationInFrames={214} component={Signoff} defaultProps={{english:true}}/>
</>;
