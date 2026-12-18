using System.Linq;
using System.Text.RegularExpressions;

namespace Duet;

internal static partial class Commands
{
    static bool Compound(string value)=>Regex.IsMatch(value,@"然后|接着|同时|并且|[，,；;]\s*(?:再|并|把|将|第|点|写|从|看|切|改|[A-Za-z]{1,3}\d+\s*(?:改|写|设))|关联窗口|(?:再|并)(?:点击|查看|调整|切换|打开)");

    static Act[]? ParseOffice(string raw,string kind,Scene scene,ObjectRef? focus)
    {
        string text=Clean(raw);
        if (text is "上一页" or "下一页") return [new("page",X:scene.Page+(text=="下一页"?1:-1))];
        var page=Regex.Match(text,@"^(?:第|转到第?)?(\d{1,6})页$");
        if (page.Success) return [new("page",X:int.Parse(page.Groups[1].Value))];
        if (text is "撤销" or "撤销上一步" or "undo") return [new("undo")];
        if (kind=="explorer") return Files(raw,scene,focus);
        if (text is "读取选中" or "读取这个") return [new("inspect",ByName(scene,"这个",focus).Id)];
        if (kind=="word")
        {
            var append=Regex.Match(raw,@"^(?:追加(?:一段|段落|正文)?|新增一段|加入一段)[：: ]\s*(.+)$",RegexOptions.Singleline);
            if (append.Success) return [new("append",Value:append.Groups[1].Value)];
            var pick=Regex.Match(text,@"^(选中|选择|读取|查看|定位)(?:第)?\s*(\d{1,7})\s*段$");
            if (pick.Success)
            {
                int n=int.Parse(pick.Groups[2].Value);
                return Paragraph(scene,n,new(pick.Groups[1].Value is "读取" or "查看" ? "inspect" : "select",n));
            }
            var edit=Regex.Match(raw,@"^(?:把|将)?(第\s*(\d{1,7})\s*段|这段|这个|刚才那段|它)\s*(?:文字)?(?:再)?(改成|改为|设为|换成|字号|字色|颜色|放大|缩小|大一点|小一点)\s*(.*)$");
            if (!edit.Success)
            {
                if (!Regex.IsMatch(text,@"^再(?:放大|缩小|大一点|小一点)$")) return null;
                var selected=ByName(scene,"这个",focus);
                return [new("size",selected.Id,X:(int)Math.Round(selected.Size*(text.Contains('大')?1.15:.85)))];
            }
            string verb=edit.Groups[3].Value, value=edit.Groups[4].Value.Trim();
            if (Compound(value)) return null;
            int id=edit.Groups[2].Success ? int.Parse(edit.Groups[2].Value) : ByName(scene,"这个",focus).Id;
            if (verb=="字号")
                return int.TryParse(Clean(value).TrimEnd('号','磅'),out int pt) ? Paragraph(scene,id,new("size",id,X:pt)) : null;
            if (verb is "放大" or "缩小" or "大一点" or "小一点")
            {
                if (value is not ("" or "一点")) return null;
                return [new("size",id,X:(int)Math.Round(scene.Find(id).Size*(verb.Contains('大')?1.15:.85)))];
            }
            string? hex=Clean(value) switch
            {
                "蓝色"=>"#325EC2","红色"=>"#E45149","黑色"=>"#161920","绿色"=>"#128467",
                _=>Regex.IsMatch(value,@"^#[0-9A-Fa-f]{6}$") ? value : null
            };
            if (hex!=null) return Paragraph(scene,id,new("color",id,hex));
            if (verb is "字色" or "颜色" || value.Length==0 || Regex.IsMatch(value,@"^\d+(磅|号)$")) return null;
            return Paragraph(scene,id,new("text",id,Unquote(value)));
        }
        if (kind!="excel") return null;
        if (text is "重算" or "重新计算") return [new("recalc")];
        var sheet=Regex.Match(text,@"^(?:切换到|切到|切换)?工作表[：: ]+(.+)$");
        if (sheet.Success) return [new("sheet",Value:Unquote(sheet.Groups[1].Value))];
        var read=Regex.Match(text,@"^(读取|查看|定位|选中|选择)\s*([A-Za-z]{1,3}[1-9]\d{0,6})$");
        if (read.Success) return Address(scene,read.Groups[2].Value,new(read.Groups[1].Value is "读取" or "查看" ? "inspect" : "select"));
        var grid=Regex.Match(raw,@"^(?:区域|表格|批量写入)\s*([A-Za-z]{1,3}[1-9]\d{0,6})[：: \r\n]+(.+)$",RegexOptions.Singleline);
        if (grid.Success)
            return Address(scene,grid.Groups[1].Value,new("grid",Value:grid.Groups[2].Value));
        var cell=Regex.Match(raw,@"^(?:把|将)?([A-Za-z]{1,3}[1-9]\d{0,6}|这个|这里|该单元格|这个单元格)\s*(公式|文本|写入|改成|改为|设为|=|填入)\s*(.+)$");
        if (!cell.Success) return null;
        string target=cell.Groups[1].Value, op=cell.Groups[2].Value, data=cell.Groups[3].Value;
        if (Compound(data)) return null;
        var act=new Act(op=="公式" ? "formula" : op=="文本" || data.StartsWith('「') ? "text" : "cell",
            Value:op=="公式" ? "="+Clean(data).TrimStart('=') : Unquote(data));
        if (!char.IsAsciiLetter(target[0])) return [act with { Id=ByName(scene,"这个",focus).Id }];
        return Address(scene,target,act);
    }

    static string Unquote(string text)=>text.Length>1 && ((text.StartsWith('「') && text.EndsWith('」')) ||
        (text.StartsWith('“') && text.EndsWith('”')) || (text.StartsWith('"') && text.EndsWith('"'))) ? text[1..^1] : text;

    static Act[] Paragraph(Scene scene,int number,Act action)
    {
        int page=(number-1)/OfficePreview.Rows+1;
        return page==scene.Page ? [action] : [new("page",X:page),action];
    }

    static Act[] Address(Scene scene,string raw,Act action)
    {
        string name=raw.ToUpperInvariant();
        var item=scene.Items.FirstOrDefault(e=>e.Name==name);
        if (item!=null) return [action with { Id=item.Id }];
        var letters=name.TakeWhile(char.IsAsciiLetter).ToArray();
        int col=letters.Aggregate(0,(n,c)=>n*26+c-'A'+1),row=int.Parse(name[letters.Length..]);
        if (col>16384 || row>1048576) throw new InvalidOperationException(I18n.T("Core.ExcelBounds"));
        int start=Math.Min((col-1)/OfficePreview.Columns*OfficePreview.Columns+1,16385-OfficePreview.Columns);
        int id=(row-1)%OfficePreview.Rows*OfficePreview.Columns+col-start+1;
        return [new("locate",Value:name),action with {Id=id}];
    }

    static Act[]? Files(string text,Scene scene,ObjectRef? focus)
    {
        if (text is "上一级" or "上级目录") return [new("up")];
        if (text is "全部文件" or "清除筛选") return [new("filter")];
        var filter=Regex.Match(text,@"^(?:筛选|查找|搜索)[：: ]+(.+)$");
        if (filter.Success) return [new("filter",Value:filter.Groups[1].Value)];
        int Resolve(string token)
        {
            if (token is "" or "这个" or "选中" or "选中的文件") return ByName(scene,"这个",focus).Id;
            var index=Regex.Match(token,@"^(?:条目|第)?([1-8])项?$");
            if (index.Success) return int.Parse(index.Groups[1].Value);
            return scene.Items.FirstOrDefault(i=>i.Name.Equals(Unquote(token),StringComparison.OrdinalIgnoreCase))?.Id
                ?? throw new InvalidOperationException(I18n.T("Core.MissingEntry"));
        }
        var move=Regex.Match(text,@"^(复制|移动|重命名|改名)\s*(.*?)\s*(?:到|为|成)\s*(.+)$");
        if (move.Success && !Compound(move.Groups[3].Value))
            return [new(move.Groups[1].Value=="复制" ? "copy" : "moveFile",Resolve(move.Groups[2].Value),Unquote(move.Groups[3].Value))];
        var pick=Regex.Match(text,@"^(选中|选择|打开|进入|查看属性|属性)\s*(.*)$");
        if (!pick.Success || Compound(pick.Groups[2].Value)) return null;
        string verb=pick.Groups[1].Value;
        return [new(verb is "选中" or "选择" ? "select" : verb is "属性" or "查看属性" ? "details" : "open",Resolve(pick.Groups[2].Value))];
    }
}
