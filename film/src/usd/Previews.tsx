import React from "react";
const ui='"Segoe UI",sans-serif';
const xy=(x:number,y:number,w:number,h:number):React.CSSProperties=>({position:"absolute",left:x,top:y,width:w,height:h});
const flex:React.CSSProperties={display:"flex",alignItems:"center"};
const Cover:React.FC<{large:boolean}>=({large})=><div style={{...xy(0,0,1152,648),fontFamily:ui,overflow:"hidden",background:"#fff8ea",color:"#232630"}}>
  <svg width={1152} height={648} style={{position:'absolute'}}>
    <circle cx={875} cy={184} r={124} fill="#ff8152" />
    {["#ffbe77","#ff965a","#f87440","#ee4e24","#c33b1b","#842b1a"].map((c,i)=>
      <polygon key={i} points={(544+i*105)+",648 "+(544+i*105)+","+(572-55*i)+" "+(650+i*105)+","+(517-55*i)+" "+(650+i*105)+",648"} fill={c} />)}
    <path d="M544 575H649V519H754V464H859V409H964V354H1069V300H1152V648H544Z" fill="#7d2415" opacity=".48"/>
    <path d="M75 174H590" stroke="#ccb994" strokeWidth="1.5"/>
  </svg>
  <div style={{...xy(76,67,570,74),...flex,gap:23,fontSize:36,fontWeight:450}}>May revenue <strong style={{fontSize:41}}>$1.8M</strong></div>
  <div style={{...xy(75,197,520,49),...flex,fontSize:29,fontWeight:650,color:'#de4b22'}}>Growth from April</div>
  <div style={{...xy(61,large?187:258,640,large?291:152),...flex,fontFamily:'"Segoe UI",sans-serif',fontSize:large?190:99,fontWeight:700,letterSpacing:large?-9:-4.7,lineHeight:1}}>+12.5%</div>
  <span style={{...xy(76,553,432,45),...flex,fontSize:18,fontWeight:550,letterSpacing:1.7}}>MONTHLY REVIEW　 /　 MAY</span>
</div>;
const Directory=()=>(
 <div style={{...xy(0,0,1120,630),background:"white",color:"#222735",fontFamily:ui}}>
   <div style={{...xy(32,2,1020,67),...flex,fontWeight:700,fontSize:25,color:"#98601d"}}>File Explorer　 /　 Project files　 ·　 3 items</div>
   <div style={{...xy(943,2,114,67),...flex,fontWeight:450,fontSize:20,color:"#737989"}}>1 / 1</div>
   <div style={{...xy(24,69,1072,1),background:"#dce2ed"}}/>
   {['Friday sync.docx','Income statement.xlsx','Monthly review.pptx'].map((v,i)=><div key={i} style={{...xy(24,86+64*i,1072,64),...flex,borderBottom:"1px solid #dce2ed"}}>
     <span style={{width:149,color:"#956326",paddingLeft:14,fontSize:20}}>{i+1}　File</span>
     <span style={{width:756,fontSize:24,fontWeight:530}}>{v}</span>
     <span style={{fontSize:20,color:'#606c7f'}}>{['13.4 KB','8.6 KB','28.8 KB'][i]}</span>
   </div>)}
 </div>);
const Table:React.FC<{stage:string}>=({stage})=>{
 const values=[['Month','Revenue','Costs'],['April','$1.6M','$1.0M'],['May','$1.8M','$1.1M'],['Total',stage==='grid'?'':'$3.4M'],['Growth',stage==='growth'?'+12.5%':'']];
 return <div style={{...xy(0,0,1120,630),background:"#fff",fontFamily:ui,color:"#222735"}}>
   <div style={{...xy(35,0,1020,69),...flex,color:'#087548',fontWeight:700,fontSize:25}}>Excel　 /　 Sheet1　 ·　 A1:F8</div>
   <div style={{...xy(943,0,114,69),...flex,color:'#737989',fontSize:20}}>1 / 1</div>
   <div style={{...xy(24,71,1071,41),background:'#f4f6fa'}}/>
   {Array.from('ABCDEF').map((v,i)=><div key={v} style={{...xy(84+i*168,71,168,41),...flex,justifyContent:'center',fontSize:19,color:'#087548'}}>{v}</div>)}
   {Array.from({length:8},(_,i)=><div key={i} style={xy(0,112+i*61,1100,61)}>
     <div style={{...xy(10,0,62,61),...flex,fontSize:19,color:'#667189'}}>{i+1}</div>
     {Array.from({length:6},(_,j)=><div key={j} style={{...xy(84+168*j,0,169,62),boxSizing:'border-box',border:'1.5px solid #e2e7ee',paddingLeft:14,...flex,fontWeight:i===0?610:490,fontSize:i===0?21.5:23,color:i>2&&j===1?'#007545':'#273243'}}>{values[i]?.[j]||''}</div>)}
   </div>)}
 </div>;
};
export const Preview:React.FC<{name:string}>=({name})=>
  name==="mid"||name==="big"?<Cover large={name==='big'}/>:name==="book"?<Directory/>:<Table stage={name}/>;
