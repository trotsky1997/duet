using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace Duet;

// Short, local intents. All data comes from the current COM snapshot. Ambiguous
// targets are refused, and all writes go through Duplex.Commit like model plans.
internal static class Monthly
{
    const string M="(?:January|February|March|April|May|June|July|August|September|October|November|December)";
    static readonly CultureInfo US=CultureInfo.GetCultureInfo("en-US");
    public static (Act[]? steps,string? response) Resolve(string spoken,OfficeDesk desk,Scene frame)
    {
        string text=Commands.Clean(spoken).TrimEnd('.').Replace("’","'").ToLowerInvariant();
        if(text=="back to explorer"&&desk.Document!=null)return ([new("folder")],null);
        if(desk.Kind=="explorer"&&text.StartsWith("open ")){
            var name=Regex.Replace(text,"^open (?:the )?","");
            var possible=frame.Items.Where(x=>x.Role=="文件"&&Path.GetFileNameWithoutExtension(x.Name).Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(possible.Length>1)throw new InvalidOperationException("More than one file matches.");
            if(possible.Length==1)return ([new("open",possible[0].Id)],"Opening the "+name+".");
        }
        if(desk.Kind=="ppt"&&text is "make the growth rate bigger" or "make the percentage bigger" or "enlarge the percentage" or "make that percentage bigger" or "make the number bigger"){
            var nums=frame.Items.Where(x=>x.Visible&&x.Text!=null&&Regex.IsMatch(x.Text,@"[0-9]\s*[%％]\s*$")).ToArray();
            if(nums.Length!=1||nums[0].Size<=0)throw new InvalidOperationException("Please specify a percentage.");
            var item=nums[0];
            int size=Math.Clamp((int)Math.Round(item.Size*1.67),6,158);
            return ([new("size",item.Id,X:size)],null);
        }
        if(desk.Kind!="excel")return default;
        bool all=text is "find the profit for each month" or "calculate monthly profit" or "calculate the profit for each month" or "calculate profit for every month" or "calculate the profit for every month" or "work out the profit for each month";
        var one=Regex.Match(text,"^(?:only )?calculate ("+M+")'s profit$",RegexOptions.IgnoreCase);
        var transfer=Regex.Match(text,"^(?:put|add|show|send) (?:the )?("+M+")(?:'s)? (?:numbers|results) (?:in|to|on) (?:the deck|a slide|the presentation|PowerPoint)$",RegexOptions.IgnoreCase);
        if(!all&&!one.Success&&!transfer.Success)return default;

        var cells=frame.Items;
        Element At(string name)=>cells.SingleOrDefault(x=>x.Name==name)??throw new InvalidOperationException("请先显示包含月度表的区域。");
        var headers=cells.Where(e=>e.Text=="Month"&&e.Name.StartsWith('A')).ToArray();
        if(headers.Length!=1)throw new InvalidOperationException("Show all revenue headers.");
        int h=int.Parse(headers[0].Name[1..]);
        if(At("B"+h).Text!="Revenue"||At("C"+h).Text!="Costs"||At("D"+h).Text!="Profit")
            throw new InvalidOperationException("Check the column headings.");
        bool margin=At("E"+h).Text=="Margin";
        var months=cells.Where(e=>e.Name.StartsWith('A')&&int.Parse(e.Name[1..])>h&&Regex.IsMatch(e.Text??"","^"+M+"$")).ToArray();
        var month=US.TextInfo.ToTitleCase((one.Success?one:transfer).Groups[1].Value);
        var rows=months.Where(e=>all||e.Text==month).Select(e=>int.Parse(e.Name[1..])).ToList();
        if(rows.Count==0||!all&&rows.Count!=1)throw new InvalidOperationException("Choose one month.");
        decimal Number(string address)=>decimal.TryParse(At(address).Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)?n:throw new InvalidOperationException(address+" must be numeric.");
        if(transfer.Success){
            var slide=desk.Brief??throw new InvalidOperationException("Open the monthly review first.");
            int Id(string name)=>slide.Items.Single(s=>s.Name==name).Id;
            int r=rows.Single();
            decimal rev=Number("B"+r),profit=Number("D"+r);
            if(r<=h+1||Number("B"+(r-1))<=0||profit!=rev-Number("C"+r))
                throw new InvalidOperationException("Check the prior month and current profit.");
            decimal diff=(rev/Number("B"+(r-1))-1)*100;
            string pct=diff.ToString("+0.##;-0.##;0",CultureInfo.InvariantCulture)+"\u2009%";
            return ([new("folder"),new("switchDoc",X:desk.BriefIndex,Value:slide.Stamp),
                 new("text",Id("Revenue"),$"{month} revenue    {rev.ToString("C0",US)}"),
                 new("text",Id("Summary"),$"Profit {profit.ToString("C0",US)}    /    Monthly growth"),
                 new("text",Id("Growth"),pct)],
                 $"I’ll add {month} revenue, profit, and the monthly growth rate.");
        }
        List<Act> edits=[];
        foreach(int row in rows){
            decimal rev=Number("B"+row);_=Number("C"+row);
            void Put(string name,string formula){
                var target=At(name);
                if(target.Formula==formula)return;
                if(!string.IsNullOrEmpty(target.Text)||!string.IsNullOrEmpty(target.Formula))
                    throw new InvalidOperationException(name+" is not empty.");
                edits.Add(new("formula",target.Id,formula));
            }
            Put("D"+row,$"=B{row}-C{row}");
            if(margin&&rev!=0)Put("E"+row,$"=D{row}/B{row}");
        }
        if(edits.Count==0)throw new InvalidOperationException("The formula already matches.");
        return (edits.ToArray(),all?$"I found {rows.Count} months of data. I’ll calculate each month’s profit and margin.":null);
    }
    public static string? Result(string input,Scene scene,Act? last)
    {
        if(last==null)return null;
        if(last.Kind=="size")return $"It’s now {scene.Find(last.Id).Size:0} points.";
        if(last.Kind=="formula"&&input.Contains("profit",StringComparison.OrdinalIgnoreCase)){
            var r=scene.Find(last.Id).Name[1..];
            string? get(string col)=>scene.Items.SingleOrDefault(i=>i.Name==col+r)?.Text;
            if(input.Contains("each month"))return "All monthly profits are ready.";
            if(decimal.TryParse(get("D"),NumberStyles.Float,CultureInfo.InvariantCulture,out var value))
                return $"{get("A")} profit is {value.ToString("C0",US)}.";
        }
        if(last.Kind=="text"&&scene.Find(last.Id).Name=="Growth")return "Done. Revenue is up "+scene.Find(last.Id).Text?.Replace("\u2009","").TrimStart('+')+".";
        return null;
    }
}
