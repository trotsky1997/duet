"""Editable, one-page PowerPoint prop for the filmed Duet task."""
from pathlib import Path
from pptx import Presentation
from pptx.util import Pt
from pptx.enum.text import MSO_ANCHOR, MSO_AUTO_SIZE
from pptx.enum.shapes import MSO_SHAPE
from pptx.dml.color import RGBColor
p=Presentation()
p.slide_width=Pt(960)
p.slide_height=Pt(540)
s=p.slides.add_slide(p.slide_layouts[6])
ink="24262D"
red="E94B28"
peach="FFAF77"
paper="FFF8EA"
def fill(q,c):
    for elem in q._element.xpath('./p:style/a:effectRef'): elem.set('idx','0')
    q.fill.solid()
    q.fill.fore_color.rgb=RGBColor.from_string(c)
    q.line.fill.background()
s.background.fill.solid()
s.background.fill.fore_color.rgb=RGBColor.from_string(paper)
def title(name,t,x,y,w,h,size,col=ink,bold=True,typ="Microsoft YaHei"):
    obj=s.shapes.add_textbox(Pt(x),Pt(y),Pt(w),Pt(h))
    obj.name=name
    b=obj.text_frame
    b.word_wrap=False
    b.auto_size=MSO_AUTO_SIZE.NONE
    b.margin_top=b.margin_bottom=b.margin_left=b.margin_right=0
    b.vertical_anchor=MSO_ANCHOR.MIDDLE
    r=b.paragraphs[0].add_run()
    r.text=t
    r.font.bold=bold
    r.font.name=typ
    r.font.size=Pt(size)
    r.font.color.rgb=RGBColor.from_string(col)
def rect(x,y,w,h,c,kind=MSO_SHAPE.RECTANGLE):
    q=s.shapes.add_shape(kind,Pt(x),Pt(y),Pt(w),Pt(h))
    fill(q,c)
def poly(points,c):
    f=s.shapes.build_freeform(*points[0],scale=Pt(1))
    f.add_line_segments(points[1:],close=True)
    fill(f.convert_to_shape(),c)
title('增长率','—',53,201,535,158,72,ink,True,'Arial')
title('本月收入','五月收入',64,57,490,57,30)
title('指标','环比增长',64,164,345,44,21,red,True)
rect(64,133,430,1.5,'DCCEB9')
title('页脚','月度经营回顾     /     MAY',64,458,380,34,15,ink,False)
# A floating sun and a sculptural staircase, in native slide geometry.
cx,cy=702,144
rect(cx-94,cy-94,188,188,'FF8052',MSO_SHAPE.OVAL)
for i in range(5):
    x=476+i*100
    y=476-i*64
    poly([(x,y),(x+100,y),(x+194,y-43),(x+94,y-43)],['FFDAA0','FFBF85','FFAE74','FF9D60','FF8650'][i])
    rect(x,y,100,65,['FE9064','FA7048','F05B36','EA4C28','D74421'][i])
    poly([(x+100,y),(x+194,y-43),(x+194,y+22),(x+100,y+65)],'BF3E28')
    if i>0:rect(x,y+64,100,540-y-64,['FE9064','D95A3A','BD4127','A63520','852D1B'][i])
folder=Path(__file__).parent/'staging'
folder.mkdir(exist_ok=True)
p.save(folder/'report.pptx')
