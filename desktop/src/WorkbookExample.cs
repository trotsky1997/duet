using I18n = Duet.I18n;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
namespace BackgroundAutomation;

internal sealed partial class ExcelComWorker
{
    static int Col(string color)=>ColorTranslator.ToOle(ColorTranslator.FromHtml(color));
    object SeedWorkbook()
    {
        if (sourcePath!=null || handedToUser || (bool)((dynamic)application!).Visible)
            throw new InvalidOperationException(I18n.T("Core.EmptyWorkbook"));
        dynamic book=workbook!;
        dynamic sheet=book.Worksheets[1];
        try{
            dynamic body=sheet.Range["A1:E8"];
            body.Font.Name="Microsoft YaHei";
            body.Font.Size=15;
            body.HorizontalAlignment=-4108;
            body.VerticalAlignment=-4108;
            body.Font.Color=Col("#263343");
            body.RowHeight=37;
            sheet.Range["A:A"].ColumnWidth=20;
            sheet.Range["B:C"].ColumnWidth=21;
            sheet.Range["D:E"].ColumnWidth=21;
            sheet.Range["A1:E1"].Interior.Color=Col("#182E2D");
            sheet.Range["A1:E1"].Font.Color=Col("#FCF8ED");
            sheet.Range["A1:E1"].Font.Bold=true;
            sheet.Range["A1:E1"].RowHeight=46;
            sheet.Range["A1"].Value2="经营月报";
            sheet.Range["B1"].Value2="上半年";
            sheet.Range["E1"].Value2="单位：万元";
            sheet.Range["E1"].Font.Size=12;
            dynamic headline=sheet.Range["A2:E2"];
            headline.Interior.Color=Col("#21634D");
            headline.Font.Color=Col("#FFFFFF");
            headline.Font.Bold=true;
            headline.Font.Size=13;
            headline.RowHeight=32;
            headline.Value2=new object[,]{{"月份","收入","成本","利润","利润率"}};
            sheet.Range["A3:C8"].Value2=new object[,]{{"一月",124,84},{"二月",138,92},{"三月",152,100},
                {"四月",160,100},{"五月",180,110},{"六月",196,121}};
            for(int row=3;row<=8;row++){
                sheet.Range["A"+row+":C"+row].Interior.Color=Col(row%2==1?"#F1F5F3":"#FAFBFA");
                sheet.Range["D"+row+":E"+row].Interior.Color=Col(row%2==1?"#E0EFE7":"#EDF8F2");
            }
            sheet.Range["D3:E8"].Font.Bold=true;
            sheet.Range["D3:E8"].Font.Color=Col("#096649");
            sheet.Range["E3:E8"].NumberFormat="0.0%";
            sheet.Range["A7:E7"].Interior.Color=Col("#FFE7CE");
            sheet.Range["A7:E7"].Font.Color=Col("#964123");
            return new {ok=true};
        }finally{Marshal.ReleaseComObject(sheet);}
    }
}
