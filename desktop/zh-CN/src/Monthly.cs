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
    const string M="(?:十[一二]?|[一二三四五六七八九])月";
    public static (Act[]? steps,string? response) Resolve(string spoken,OfficeDesk desk,Scene frame)
    {
        var text=Commands.Clean(spoken).Replace(" ","").Replace("，","");
        if(text=="回到资源管理器"&&desk.Document!=null)return ([new("folder")],null);
        if(desk.Kind=="explorer"&&text.StartsWith("打开")&&text.Length>2){
            var possible=frame.Items.Where(x=>x.Role=="文件"&&Path.GetFileNameWithoutExtension(x.Name)==text[2..]).ToArray();
            if(possible.Length>1)throw new InvalidOperationException("有多个同名文件，请补全扩展名。");
            if(possible.Length==1)return ([new("open",possible[0].Id)],"好，正在打开"+text[2..]+"。");
        }
        if(desk.Kind=="ppt"&&text=="把涨幅放大一点"){
            var nums=frame.Items.Where(x=>x.Visible&&x.Text!=null&&Regex.IsMatch(x.Text,@"[0-9]\s*[%％]\s*$")).ToArray();
            if(nums.Length!=1||nums[0].Size<=0)throw new InvalidOperationException("请指定一个百分比文本框。");
            var item=nums[0];
            int size=Math.Clamp((int)Math.Round(item.Size*1.67),6,158);
            return ([new("size",item.Id,X:size)],null);
        }
        if(desk.Kind=="word"&&text=="把标题放大一点"&&frame.Page==1)
            return ([new("size",1,X:Math.Clamp((int)frame.Find(1).Size+4,12,120))],null);
        if(desk.Kind!="excel")return default;
        bool all=text is "帮我算一下每个月的利润" or "计算每个月的利润" or "计算各月利润";
        var one=Regex.Match(text,"^(?:只算|计算)("+M+")的利润$");
        var transfer=Regex.Match(text,"^把("+M+")的结果写进简报$");
        if(!all&&!one.Success&&!transfer.Success)return default;

        var cells=frame.Items;
        Element At(string name)=>cells.SingleOrDefault(x=>x.Name==name)??throw new InvalidOperationException("请先显示包含月度表的区域。");
        var headers=cells.Where(e=>e.Text=="月份"&&e.Name.StartsWith('A')).ToArray();
        if(headers.Length!=1)throw new InvalidOperationException("需要同时显示月份、收入、成本与利润的列标题。");
        int h=int.Parse(headers[0].Name[1..]);
        if(At("B"+h).Text!="收入"||At("C"+h).Text!="成本"||At("D"+h).Text!="利润")
            throw new InvalidOperationException("请检查 A 到 D 列的标题是否为月份、收入、成本和利润。");
        bool margin=At("E"+h).Text=="利润率";
        var months=cells.Where(e=>e.Name.StartsWith('A')&&int.Parse(e.Name[1..])>h&&Regex.IsMatch(e.Text??"","^"+M+"$")).ToArray();
        var month=(one.Success?one:transfer).Groups[1].Value;
        var rows=months.Where(e=>all||e.Text==month).Select(e=>int.Parse(e.Name[1..])).ToList();
        if(rows.Count==0||!all&&rows.Count!=1)throw new InvalidOperationException("没有找到唯一的目标月份。");
        decimal Number(string address)=>decimal.TryParse(At(address).Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)?n:throw new InvalidOperationException(address+" 尚无有效数字。");
        if(transfer.Success){
            var slide=desk.Brief??throw new InvalidOperationException("请先打开配套简报。");
            int Id(string name)=>slide.Items.Single(s=>s.Name==name).Id;
            int r=rows.Single();
            decimal rev=Number("B"+r),profit=Number("D"+r);
            if(r<=h+1||Number("B"+(r-1))<=0||profit!=rev-Number("C"+r))
                throw new InvalidOperationException("请核对上月收入和本月利润。");
            decimal diff=(rev/Number("B"+(r-1))-1)*100;
            string pct=diff.ToString("+0.##;-0.##;0",CultureInfo.InvariantCulture)+"\u2009%";
            return ([new("folder"),new("switchDoc",X:desk.BriefIndex,Value:slide.Stamp),
                 new("text",Id("本月收入"),$"{month}收入  {rev:0.##} 万元"),
                 new("text",Id("指标"),$"利润 {profit:0.##} 万元    /    收入环比"),
                 new("text",Id("增长率"),pct)],
                 $"好，把{month}的收入、利润和环比写进简报。");
        }
        List<Act> edits=[];
        foreach(int row in rows){
            decimal rev=Number("B"+row);_=Number("C"+row);
            void Put(string name,string formula){
                var target=At(name);
                if(target.Formula==formula)return;
                if(!string.IsNullOrEmpty(target.Text)||!string.IsNullOrEmpty(target.Formula))
                    throw new InvalidOperationException(name+" 已有内容，请先核对。");
                edits.Add(new("formula",target.Id,formula));
            }
            Put("D"+row,$"=B{row}-C{row}");
            if(margin&&rev!=0)Put("E"+row,$"=D{row}/B{row}");
        }
        if(edits.Count==0)throw new InvalidOperationException("目标月份已有相同公式。");
        return (edits.ToArray(),all?$"找到了{rows.Count}个月的数据。我会逐行计算利润"+(margin?"和利润率。":"。"):null);
    }
    public static string? Result(string input,Scene scene,Act? last)
    {
        if(last==null)return null;
        if(last.Kind=="size")return $"已放大到 {scene.Find(last.Id).Size:0} 磅。";
        if(last.Kind=="formula"&&input.Contains("利润")){
            var r=scene.Find(last.Id).Name[1..];
            string? get(string col)=>scene.Items.SingleOrDefault(i=>i.Name==col+r)?.Text;
            if(input.Contains("每个")||input.Contains("各月"))return "这几个月的利润都算好了。";
            if(decimal.TryParse(get("D"),NumberStyles.Float,CultureInfo.InvariantCulture,out var value))
                return $"{get("A")}利润 {value:0.##}"+(scene.Items.Any(i=>i.Text?.Contains("单位：万元")==true)?" 万元。":"。");
        }
        if(last.Kind=="text"&&input.EndsWith("简报"))return "已经写入，收入环比是"+scene.Find(last.Id).Text?.Replace("\u2009","").TrimStart('+')+"。";
        return null;
    }
}
