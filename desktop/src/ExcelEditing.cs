using I18n = Duet.I18n;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Duet;

namespace BackgroundAutomation;

internal sealed partial class ExcelComWorker
{
    const int Rows = OfficePreview.Rows, Cols = OfficePreview.Columns;
    string[] sheets = [];
    int sheetIndex, top=1, left=1;
    string Sheet => sheets[sheetIndex];
    readonly Stack<(string Sheet,Bounds Area,Data Before,string After)> edits = new();

    sealed record Data(object?[][] Values,object?[][] Formulas)
    {
        public string? Formula(int row,int col) => Formulas[row][col] is string f && f.StartsWith('=') &&
            !Equals(f,Values[row][col]) ? f : null;
        public string Stamp => Wire.Fingerprint(new { Values,Formulas });
    }

    static string Display(object? value)
    {
        if (value == null) return "";
        if (value is bool flag) return flag ? "TRUE" : "FALSE";
        if (value is double d) return d.ToString("G15",CultureInfo.InvariantCulture);
        if (value is string text) return text;
        var json=JsonSerializer.SerializeToElement(value);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("display",out var v)
            ? v.GetString() ?? "#ERROR" : json.ToString();
    }

    static Data Fetch(object range,Bounds area)
    {
        object? values = ((dynamic)range).Value2;
        object? formulas = ((dynamic)range).Formula;
        return new(Grid(values,area),Grid(formulas,area));
    }

    static string Address(int row,int col) => new Bounds(row,col,row,col).Address.Split(':')[0];
    static string Canonical(string formula) => formula.Replace(" ","").ToUpperInvariant();
    static string CheckFormula(string formula)
    {
        formula=Canonical(formula);
        if (formula.Length is < 2 or > 512 || !formula.StartsWith('=') ||
            !Regex.IsMatch(formula,@"\A=[A-Z0-9$():,.+\-*/^%=<>]+\z"))
            throw new ArgumentException(I18n.T("Core.FormulaScope"));
        foreach (Match word in Regex.Matches(formula,@"[A-Z]+"))
        {
            int pos=word.Index+word.Length;
            if (pos<formula.Length && formula[pos]=='(' &&
                word.Value is "SUM" or "AVERAGE" or "MAX" or "MIN" or "COUNT" or "COUNTA" or "ROUND" or "ABS" or "IF")
                continue;
            var cell=Regex.Match(formula[word.Index..],@"^[A-Z]{1,3}\$?[1-9][0-9]*");
            if (!cell.Success) throw new ArgumentException(I18n.T("Core.UnsupportedFormula"));
            ParseCell(cell.Value);
        }
        return formula;
    }

    Scene Snapshot(bool render=true)
    {
        var area=new Bounds(top,left,top+Rows-1,left+Cols-1);
        int end=top;
        var data=WithRange(Sheet,area,r =>
        {
            object tab = ((dynamic)r).Worksheet;
            try
            {
                object used=((dynamic)tab).UsedRange;
                try
                {
                    object rows=((dynamic)used).Rows;
                    try { end=Math.Max(top,(int)((dynamic)used).Row+(int)((dynamic)rows).Count-1); }
                    finally { Release(rows); }
                }
                finally { Release(used); }
            }
            finally { Release(tab); }
            return Fetch(r,area);
        });
        var elements = new List<Element>(Rows*Cols);
        for(int i=0;i<Rows;i++)
            for(int j=0;j<Cols;j++)
                elements.Add(OfficePreview.Cell(i*Cols+j,Address(top+i,left+j),Display(data.Values[i][j]),data.Formula(i,j)));
        return OfficePreview.Make("excel",$"Excel   /   {Sheet}    ·    {area.Address}",Sheet,
            (top-1)/Rows+1,(end-1)/Rows+1,elements.ToArray(),$"excel/{sheetIndex}/{top}/{left}",render,sheets,data.Stamp);
    }

    void Locate(string address)
    {
        var cell=ParseCell(address);
        top=(cell.Row-1)/Rows*Rows+1;
        left=Math.Min((cell.Column-1)/Cols*Cols+1,16384-Cols+1);
    }

    static object Literal(string text)
    {
        if (text.Equals("TRUE",StringComparison.OrdinalIgnoreCase)) return true;
        if (text.Equals("FALSE",StringComparison.OrdinalIgnoreCase)) return false;
        if (Regex.IsMatch(text,@"^-?(0|[1-9]\d*)(\.\d+)?$") && text.Count(char.IsDigit)<=15 &&
            double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double d) && double.IsFinite(d)) return d;
        return text;
    }

    static void Restore(object range,Bounds area,Data backup)
    {
        var values=Array.CreateInstance(typeof(object),[area.Rows,area.Columns],[1,1]);
        for(int r=0;r<area.Rows;r++)
            for(int c=0;c<area.Columns;c++)
            {
                var value=backup.Values[r][c];
                object? item=backup.Formula(r,c) ?? (value is string s ? "'"+s : value);
                values.SetValue(item,r+1,c+1);
            }
        ((dynamic)range).Formula=area.Rows*area.Columns==1 ? values.GetValue(1,1) : values;
    }

    Scene Edit(JsonElement args)
    {
        var step=args.GetProperty("action").Deserialize<Act>(Wire.Json)!;
        var before=Snapshot(false);
        if (before.Stamp!=StringArgument(args,"stamp")) throw new InvalidOperationException(I18n.T("Core.SheetChanged"));
        step.Check(before,"excel");
        if (!DesktopSession.HasInteractiveDesktop()) throw new InvalidOperationException(I18n.T("Core.NoDesktop"));
        if (step.Kind=="page") { top=(step.X-1)*Rows+1; return Snapshot(); }
        if (step.Kind=="locate") { Locate(step.Value); return Snapshot(); }
        if (step.Kind=="sheet")
        {
            int i=Array.FindIndex(sheets,s=>s.Equals(step.Value,StringComparison.OrdinalIgnoreCase));
            if (i<0) throw new InvalidOperationException(I18n.T("Core.MissingSheet"));
            sheetIndex=i;
            top=left=1;
            return Snapshot();
        }
        if (step.Kind=="recalc") { Calculate(); return Snapshot(); }
        if (step.Kind=="undo")
        {
            if (!edits.TryPeek(out var last) || last.Sheet!=Sheet) throw new InvalidOperationException(I18n.T("Core.UndoSheet"));
            WithRange(Sheet,last.Area,r =>
            {
                if (Fetch(r,last.Area).Stamp!=last.After) throw new InvalidOperationException(I18n.T("Core.RangeChanged"));
                Restore(r,last.Area,last.Before);
                if (Fetch(r,last.Area).Stamp!=last.Before.Stamp) throw new InvalidOperationException(I18n.T("Core.UndoRange"));
                return true;
            });
            edits.Pop();
            Locate(Address(last.Area.Top,last.Area.Left));
            return Snapshot();
        }
        string start=before.Find(step.Id).Name;
        var anchor=ParseCell(start);
        bool formula=step.Kind=="formula";
        object?[][] values;
        if (step.Kind=="grid")
        {
            var rows=step.Value.ReplaceLineEndings("\n").Split('\n');
            values=rows.Select(line=>line.Split('\t').Select(v=>v.Length==0 ? null : Literal(v)).ToArray()).ToArray();
        }
        else values=[[formula ? CheckFormula(step.Value) : step.Kind=="text" ? step.Value : Literal(step.Value)]];
        var area=new Bounds(anchor.Row,anchor.Column,anchor.Row+values.Length-1,anchor.Column+values[0].Length-1);
        area.Validate();
        if (values.Any(row=>row.Length!=area.Columns)) throw new ArgumentException(I18n.T("Core.Columns"));
        var backup=WithRange(Sheet,area,r =>
        {
            if (((dynamic)r).MergeCells is not false || ((dynamic)r).HasArray is not false)
                throw new InvalidOperationException(I18n.T("Core.Merged"));
            return Fetch(r,area);
        });
        Write(JsonSerializer.SerializeToElement(new { sheet=Sheet,start,values,formulas=formula }));
        Calculate();
        var readback=WithRange(Sheet,area,r=>Fetch(r,area));
        edits.Push((Sheet,area,backup,readback.Stamp));
        for(int r=0;r<area.Rows;r++)
            for(int c=0;c<area.Columns;c++)
            {
                bool ok=formula ? Canonical(readback.Formula(r,c) ?? "")==(string)values[r][c]! :
                    readback.Formula(r,c)==null && Equals(readback.Values[r][c],values[r][c]);
                if (!ok) throw new InvalidOperationException(I18n.T("Core.ExcelCheck"));
            }
        return Snapshot();
    }
}
