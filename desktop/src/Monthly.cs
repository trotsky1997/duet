using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Duet;

// Commands and sample labels vary by locale. Formulas, validation, readback
// and action dispatch use one pipeline for both spreadsheets.
internal static class Monthly
{
    static string MonthPattern => I18n.IsEnglish
        ? "(?:January|February|March|April|May|June|July|August|September|October|November|December)"
        : "(?:十[一二]?|[一二三四五六七八九])月";

    static string Normalize(string spoken)
    {
        var input=Commands.Clean(spoken);
        return I18n.IsEnglish
            ? input.TrimEnd('.').Replace('’','\'').ToLowerInvariant()
            : input.Replace(" ","").Replace("，","");
    }

    static bool AllMonths(string text) => text is
        "帮我算一下每个月的利润" or "计算每个月的利润" or "计算各月利润" or
        "find the profit for each month" or "calculate monthly profit" or "calculate the profit for each month" or
        "calculate profit for every month" or "calculate the profit for every month" or "work out the profit for each month";

    public static (Act[]? steps,string? response) Resolve(string spoken,OfficeDesk desk,Scene frame)
    {
        var text=Normalize(spoken);
        if(desk.Document!=null && text is "回到资源管理器" or "back to explorer")return ([new("folder")],null);
        if(desk.Kind=="explorer"){
            var open=Regex.Match(text,I18n.IsEnglish ? "^open (?:the )?(.+)$" : "^打开(.+)$");
            if(!open.Success)return default;
            var name=open.Groups[1].Value;
            var possible=frame.Items.Where(x=>x.Role=="文件" &&
                Path.GetFileNameWithoutExtension(x.Name).Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(possible.Length>1)throw new InvalidOperationException(I18n.T("Logic.MultipleFiles"));
            if(possible.Length==1)return ([new("open",possible[0].Id)],I18n.T("Logic.OpeningFile",name));
            return default;
        }
        if(desk.Kind=="ppt" && text is "把涨幅放大一点" or "make the growth rate bigger" or
            "make the percentage bigger" or "enlarge the percentage" or "make that percentage bigger" or "make the number bigger"){
            var nums=frame.Items.Where(x=>x.Visible&&x.Text!=null&&Regex.IsMatch(x.Text,@"[0-9]\s*[%％]\s*$")).ToArray();
            if(nums.Length!=1||nums[0].Size<=0)throw new InvalidOperationException(I18n.T("Logic.SpecifyPercent"));
            var item=nums[0];
            int size=Math.Clamp((int)Math.Round(item.Size*1.67),6,158);
            return ([new("size",item.Id,X:size)],null);
        }
        if(desk.Kind=="word" && frame.Page==1 && text is "把标题放大一点" or "make the title bigger" or "enlarge title")
            return ([new("size",1,X:Math.Clamp((int)frame.Find(1).Size+4,12,120))],null);
        if(desk.Kind!="excel")return default;

        bool all=AllMonths(text);
        const RegexOptions matchCase=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        var one=Regex.Match(text,I18n.IsEnglish
            ? $"^(?:only )?calculate ({MonthPattern})'s profit$"
            : $"^(?:只算|计算)({MonthPattern})的利润$",matchCase);
        var transfer=Regex.Match(text,I18n.IsEnglish
            ? $"^(?:put|add|show|send) (?:the )?({MonthPattern})(?:'s)? (?:numbers|results) (?:in|to|on) (?:the deck|a slide|the presentation|PowerPoint)$"
            : $"^把({MonthPattern})的结果写进简报$",matchCase);
        if(!all&&!one.Success&&!transfer.Success)return default;

        var cells=frame.Items;
        Element At(string name)=>cells.SingleOrDefault(x=>x.Name==name)
            ?? throw new InvalidOperationException(I18n.T("Logic.ShowRegion"));
        var headers=cells.Where(e=>e.Text==I18n.T("Logic.Month")&&e.Name.StartsWith('A')).ToArray();
        if(headers.Length!=1)throw new InvalidOperationException(I18n.T("Logic.ShowHeaders"));
        int h=int.Parse(headers[0].Name[1..],CultureInfo.InvariantCulture);
        if(At("B"+h).Text!=I18n.T("Logic.Revenue")||At("C"+h).Text!=I18n.T("Logic.Costs")||At("D"+h).Text!=I18n.T("Logic.Profit"))
            throw new InvalidOperationException(I18n.T("Logic.CheckHeaders"));
        bool margin=At("E"+h).Text==I18n.T("Logic.Margin");
        string nameToFind=(one.Success?one:transfer).Groups[1].Value;
        var rows=cells.Where(e=>e.Name.StartsWith('A') && int.Parse(e.Name[1..])>h &&
            Regex.IsMatch(e.Text??"","^"+MonthPattern+"$",matchCase) &&
            (all || string.Equals(e.Text,nameToFind,StringComparison.OrdinalIgnoreCase)))
            .Select(e=>int.Parse(e.Name[1..])).ToList();
        if(rows.Count==0||!all&&rows.Count!=1)throw new InvalidOperationException(I18n.T("Logic.ChooseMonth"));
        decimal Number(string address)=>decimal.TryParse(At(address).Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)
            ? n : throw new InvalidOperationException(I18n.T("Logic.NumericValue",address));
        if(transfer.Success){
            var slide=desk.Brief??throw new InvalidOperationException(I18n.T("Logic.OpenReview"));
            int Id(string name){
                var found=slide.Items.Where(s=>s.Name==name).ToArray();
                return found.Length==1 ? found[0].Id : throw new InvalidOperationException(I18n.T("Logic.CheckShape",name));
            }
            int r=rows.Single();
            string? month=At("A"+r).Text;
            decimal rev=Number("B"+r),profit=Number("D"+r);
            if(r<=h+1||Number("B"+(r-1))<=0||profit!=rev-Number("C"+r))
                throw new InvalidOperationException(I18n.T("Logic.CheckData"));
            decimal diff=(rev/Number("B"+(r-1))-1)*100;
            string pct=diff.ToString("+0.##;-0.##;0",CultureInfo.InvariantCulture)+"\u2009%";
            return ([new("folder"),new("switchDoc",X:desk.BriefIndex,Value:slide.Stamp),
                 new("text",Id(I18n.T("Logic.RevenueShape")),I18n.T("Logic.RevenueLine",month,rev)),
                 new("text",Id(I18n.T("Logic.SummaryShape")),I18n.T("Logic.SummaryLine",profit)),
                 new("text",Id(I18n.T("Logic.GrowthShape")),pct)],
                 I18n.T("Logic.TransferReply",month));
        }
        List<Act> edits=[];
        foreach(int row in rows){
            decimal rev=Number("B"+row);_=Number("C"+row);
            void Put(string name,string formula){
                var target=At(name);
                if(target.Formula==formula)return;
                if(!string.IsNullOrEmpty(target.Text)||!string.IsNullOrEmpty(target.Formula))
                    throw new InvalidOperationException(I18n.T("Logic.CheckCell",name));
                edits.Add(new("formula",target.Id,formula));
            }
            Put("D"+row,$"=B{row}-C{row}");
            if(margin&&rev!=0)Put("E"+row,$"=D{row}/B{row}");
        }
        if(edits.Count==0)throw new InvalidOperationException(I18n.T("Logic.MatchingFormula"));
        return (edits.ToArray(),all ? I18n.T(margin ? "Logic.StartMargin" : "Logic.StartProfit",rows.Count) : null);
    }

    public static string? Result(string input,Scene scene,Act? last)
    {
        if(last==null)return null;
        if(last.Kind=="size")return I18n.T("Logic.NewSize",scene.Find(last.Id).Size);
        if(last.Kind=="formula" && input.Contains(I18n.T("Logic.Profit"),StringComparison.OrdinalIgnoreCase)){
            if(AllMonths(Normalize(input)))return I18n.T("Logic.AllProfits");
            var r=scene.Find(last.Id).Name[1..];
            string? get(string col)=>scene.Items.SingleOrDefault(i=>i.Name==col+r)?.Text;
            if(decimal.TryParse(get("D"),NumberStyles.Float,CultureInfo.InvariantCulture,out var value)){
                bool currency=scene.Items.Any(i=>i.Text?.Contains(I18n.IsEnglish ? "USD" : "单位：万元")==true);
                return I18n.T(currency ? "Logic.ProfitResult" : "Logic.ProfitNumber",get("A"),value);
            }
        }
        if(last.Kind=="text"&&scene.Find(last.Id).Name==I18n.T("Logic.GrowthShape")){
            var pct=scene.Find(last.Id).Text?.Replace("\u2009","");
            if(pct?.EndsWith('%')==true)
                return I18n.T(pct.StartsWith('+') ? "Logic.GrowthUp" : "Logic.GrowthOther",pct.TrimStart('+'));
        }
        return null;
    }
}
