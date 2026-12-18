using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace Duet;

// A readback view. Geometry belongs to the preview, never to an Office HWND.
// No Selection, Activate, system clipboard or simulated input is needed to paint it.
internal static class OfficePreview
{
    public const int Rows = 8, Columns = 6;
    const int Width = 1120, Height = 630;
    public static Element Row(int id,string name,string text,string role,int offset,double size=0,string color="") =>
        new(id,name,text,24,86+offset*64,1072,63,size,color,id,role);
    public static Element Cell(int index,string name,string value,string? formula) =>
        new(index+1,name,value,84+index%Columns*168,112+index/Columns*61,167,60,
            ShapeId:index+1,Role:"单元格",Formula:formula);

    public static Scene Make(string kind,string heading,string section,int page,int pages,Element[] items,
        string scope,bool render=true,string[]? sheets=null,string revision="")
    {
        var stamp = Wire.Fingerprint(new { kind,section,page,pages,items,scope,sheets,revision });
        var view = new Scene(Width,Height,items,"",stamp,page,pages,SlideId:page,Scope:scope,Section:section,Sheets:sheets);
        if (!render) return view;
        using var bitmap = new Bitmap(Width,Height,PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);
        using var title = new Font("Microsoft YaHei UI",25,FontStyle.Bold,GraphicsUnit.Pixel);
        using var body = new Font("Microsoft YaHei UI",22,GraphicsUnit.Pixel);
        using var small = new Font("Microsoft YaHei UI",19,GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Color.FromArgb(39,47,61));
        using var gray = new SolidBrush(Color.FromArgb(102,113,130));
        using var accent = new SolidBrush(kind switch { "excel" => Color.FromArgb(25,117,84),
            "word" => Color.FromArgb(43,92,170), _ => Color.FromArgb(137,89,29) });
        using var pale = new SolidBrush(Color.FromArgb(243,246,249));
        using var grid = new Pen(Color.FromArgb(222,228,235));
        using var format = new StringFormat { Trimming=StringTrimming.EllipsisCharacter,
            LineAlignment=StringAlignment.Center, FormatFlags=StringFormatFlags.NoWrap };
        void Text(string value,Font font,Brush brush,int x,int y,int w,int h)
            => g.DrawString(value.ReplaceLineEndings(" "),font,brush,new RectangleF(x,y,w,h),format);
        Text(heading,title,accent,32,5,860,60);
        Text($"{page} / {pages}",small,gray,932,5,160,60);
        g.DrawLine(grid,24,69,1096,69);
        if (kind == "excel")
        {
            g.FillRectangle(pale,24,72,1070,40);
            for (int i=0;i<Columns;i++)
                Text(items[i].Name.TrimEnd("0123456789".ToCharArray()),small,accent,95+i*168,72,152,40);
            for (int j=0;j<Rows;j++)
            {
                string row = new(items[j*Columns].Name.Where(char.IsDigit).ToArray());
                Text(row,small,gray,6,112+j*61,77,60);
            }
        }
        if (items.Length == 0) Text(I18n.T("Core.NoMatch"),body,gray,40,92,965,65);
        foreach (var item in items)
        {
            int x=(int)item.X, y=(int)item.Y, w=(int)item.W, h=(int)item.H;
            if (kind == "excel")
            {
                g.DrawRectangle(grid,x,y,w+1,h+1);
                Text(item.Text ?? "",body,item.Formula == null ? ink : accent,x+8,y,w-14,h);
            }
            else
            {
                g.DrawLine(grid,x,y+h,x+w,y+h);
                Text(kind=="word" ? item.Name : $"{item.Id}  {item.Role}",small,accent,x+8,y,130,h);
                Text(kind=="word" ? string.IsNullOrEmpty(item.Text) ? I18n.T("Core.EmptyParagraph") : item.Text : item.Name,
                    body,ink,x+147,y,w-330,h);
                Text(kind=="word" ? (item.Size>0 ? I18n.T("Core.Points", item.Size) : I18n.T("Core.Mixed")) : item.Text ?? "",
                    small,gray,x+w-164,y,157,h);
            }
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream,ImageFormat.Png);
        return view with { Png=Convert.ToBase64String(stream.ToArray()) };
    }
}
