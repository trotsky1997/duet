using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Duet;

internal static partial class Commands
{
    public static string Clean(string text) => text.Trim().TrimEnd('。','!','！','？','?','，',',').Trim();
    public static string Control(string text) => Clean(text).TrimEnd('.').ToLowerInvariant() switch
    {
        "暂停" or "先暂停" or "等一下" or "停一下" or "先停一下" or "等等" or "pause" or
            "hold on" or "hold on a second" or "wait a second" or "pause for a second" or
            "pause there" or "stop for a moment" => "pause",
        "继续" or "继续吧" or "恢复" or "接着干" or "继续执行" or "resume" => "resume",
        "停止" or "停" or "取消" or "取消任务" or "全部停止" or "stop" => "stop",
        "进度" or "进度如何" or "到哪了" or "做到哪了" or "现在做到哪儿了" or "status" => "status",
        _ => ""
    };

    public static bool IsQuestion(string text) => Regex.IsMatch(text,
        @"^(聊聊|请问|为什么|怎么|什么|你觉得|说说|解释|问一下|问你|聊一下|聊：|聊:|what |why |how )|[？?]$",RegexOptions.IgnoreCase);
    public static bool IsWork(string text) => Regex.IsMatch(text,
        @"^(请|帮我|麻烦)?(把|将|改成|调整|移动|换|删|先|改为|不要|算了|保留|放大|缩小|添加|点|标出|指出|打开|(?:根据|参考|按照).{0,50}(?:改|写|填|更新)|undo|click |move |change |make )",RegexOptions.IgnoreCase);

    static string RoleName(string role) => role switch
    {
        "标题" => I18n.T("Logic.Title"),
        "副标题" => I18n.T("Logic.Subtitle"),
        "页脚" => I18n.T("Logic.Footer"),
        _ => role
    };

    public sealed class UnclearRole(string name) :
        InvalidOperationException(I18n.T("Logic.UnclearRole",RoleName(name)));

    static Element ByName(Scene scene,string name,ObjectRef? focus)
    {
        if (name.StartsWith("对象") && name.Length > 2 && int.TryParse(name[2..],out int id))
            return scene.Find(id);
        if (name is "标题" or "副标题" or "页脚")
        {
            var choices = scene.Items.Where(i => i.Visible && i.Role == name).ToArray();
            if (choices.Length == 1) return choices[0];
            throw new UnclearRole(name);
        }
        var selected = focus?.Resolve(scene) ?? throw new InvalidOperationException(I18n.T("Logic.SelectFirst"));
        string? role = name.EndsWith("副标题") ? "副标题" : name.EndsWith("标题") ? "标题" : name.EndsWith("页脚") ? "页脚" : null;
        if (role != null && selected.Role != role && (selected.Role != "" || selected.Text == null))
            throw new InvalidOperationException(I18n.T("Logic.WrongRole",RoleName(role)));
        return selected;
    }

    const string Subject = @"(?:对象\s*\d{1,4}|副标题|标题|页脚|(?:(?:刚才|刚刚|上次)(?:的)?(?:那个|这个)?|这个|那个|它|选中的)(?:副标题|标题|页脚|对象|文本框)?)";

    // Translate only command verbs. Pass names and content unchanged to
    // the same target-specific validation used by the original commands.
    static string LocalAlias(string raw,string kind)
    {
        string input=Clean(raw).TrimEnd('.').ToLowerInvariant();
        string? action=input switch
        {
            "refresh" => "刷新",
            "undo" => "撤销",
            "previous page" => "上一页",
            "next page" => "下一页",
            "back to explorer" or "back to folder" => "返回目录",
            "enlarge title" or "make the title bigger" when kind=="ppt" => "标题放大",
            "open selected" when kind=="explorer" => "打开选中",
            "up one level" when kind=="explorer" => "上一级",
            "properties" when kind=="explorer" => "查看属性",
            "clear filter" when kind=="explorer" => "清除筛选",
            "read selection" when kind is "word" or "excel" => "读取选中",
            "recalculate" when kind=="excel" => "重算",
            _ => null
        };
        if(action!=null)return action;
        const RegexOptions options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        var switchCopy=Regex.Match(input,@"^switch copy\s+(\d{1,4})$");
        if(switchCopy.Success)return "切换副本"+switchCopy.Groups[1].Value;
        if(kind=="explorer"){
            var file=Regex.Match(raw,@"^(open|filter|select)\s+(.+)$",options);
            if(file.Success){
                string verb=file.Groups[1].Value.ToLowerInvariant() switch {
                    "open"=>"打开","filter"=>"筛选 ",_=>"选中"
                };
                return verb+file.Groups[2].Value;
            }
        }
        if(kind=="word"){
            var append=Regex.Match(raw,@"^append paragraph[ :]+\s*(.+)$",options|RegexOptions.Singleline);
            if(append.Success)return "追加段落："+append.Groups[1].Value;
            var read=Regex.Match(input,@"^(read|select) paragraph (\d{1,7})$");
            if(read.Success)return (read.Groups[1].Value=="read"?"读取":"选中")+read.Groups[2].Value+"段";
        }
        if(kind=="excel"){
            var edit=Regex.Match(raw,@"^([a-z]{1,3}[1-9]\d{0,6})\s+(formula|text)\s+(.+)$",options);
            if(edit.Success)return edit.Groups[1].Value+
                (edit.Groups[2].Value.Equals("formula",StringComparison.OrdinalIgnoreCase)?"公式":"文本")+edit.Groups[3].Value;
            var read=Regex.Match(input,@"^(read|select) ([a-z]{1,3}[1-9]\d{0,6})$");
            if(read.Success)return (read.Groups[1].Value=="read"?"读取":"选中")+read.Groups[2].Value;
        }
        return raw;
    }

    public static Act[]? Parse(string text, string kind, Scene scene, ObjectRef? focus = null)
    {
        if(kind!="window")text=LocalAlias(text,kind);
        var input = Clean(text);
        if (kind!="window")
        {
            if (input=="刷新") return [new("refresh")];
            if (input is "返回目录" or "回到目录" or "返回资源管理器") return [new("folder")];
            var switchDoc=Regex.Match(input,@"^切换副本\s*(\d{1,4})$");
            if (switchDoc.Success) return [new("switchDoc",X:int.Parse(switchDoc.Groups[1].Value))];
            if (kind!="ppt" && ParseOffice(text,kind,scene,focus) is { } commands) return commands;
        }
        if (kind == "ppt")
        {
            var add = Regex.Match(input,@"^(?:新增一页|追加一页|新建一页)[：:]\s*(.+)$",RegexOptions.Singleline);
            if (add.Success) return [new("add", Value:add.Groups[1].Value)];
            if (input is "撤销" or "撤销上一步" or "undo") return [new("undo")];
            if (input == "下一页") return [new("page",X:scene.Page+1)];
            if (input == "上一页") return [new("page",X:scene.Page-1)];
            var page = Regex.Match(input,@"^(?:切到|查看|打开|转到)?第?(\d{1,4})页$");
            if (page.Success) return [new("page",X:int.Parse(page.Groups[1].Value))];
            var select = Regex.Match(input,@"^(?:选中|选取|选择)\s*(" + Subject + @")$");
            if (select.Success) return [new("select",ByName(scene,select.Groups[1].Value,focus).Id)];
            var relative = Regex.Match(input,@"^(?:请|帮我)?(?:把|将)?(" + Subject +
                @")?\s*(?:的)?(?:文字|字号|字体)?\s*再?(放大|缩小|调大|调小|大|小)(一点点|一点儿?|一些|点|一号|[0-9]{1,3}[%％磅号]?)?$");
            if (relative.Success)
            {
                var item = ByName(scene,relative.Groups[1].Value,focus);
                bool grow = relative.Groups[2].Value.EndsWith("大");
                var amount = relative.Groups[3].Value;
                bool percent = amount.EndsWith('%') || amount.EndsWith('％');
                bool number = int.TryParse(amount.TrimEnd('%','％','磅','号'),out int n);
                if (item.Text == null)
                {
                    if (number && !percent) throw new InvalidOperationException(I18n.T("Logic.ScaleByPercent"));
                    return [new("scale",item.Id,X:100 + (grow ? 1 : -1)*(number ? n : 15))];
                }
                if (item.Size <= 0) throw new InvalidOperationException(I18n.T("Logic.MixedSize"));
                double step = number && !percent ? n : amount == "一号" ? 1 : item.Size*(number ? n : 15)/100;
                return [new("size",item.Id,X:(int)Math.Round(item.Size + (grow ? step : -step)))];
            }
            var edit = Regex.Match(input,@"^(?:把|将)?(" + Subject + @")\s*(?:文字)?(?:再)?(?:改成|改为|换成|改到|设为|换为|改一下为|设置为|变成|移到|移动到|缩放到|字号|颜色|字色)\s*(.*)$");
            if (edit.Success)
            {
                int id = ByName(scene,edit.Groups[1].Value,focus).Id;
                string value = edit.Groups[2].Value.Trim();
                string verb = input[..(input.Length-value.Length)].TrimEnd();
                if (verb.EndsWith("字号") && int.TryParse(value.TrimEnd('号','磅'),out int pt)) return [new("size",id,X:pt)];
                if (verb.EndsWith("缩放到") && int.TryParse(value.TrimEnd('%','％'),out int percent)) return [new("scale",id,X:percent)];
                var position = Regex.Match(value,@"^(\d{1,5})\s*[,， ]\s*(\d{1,5})$");
                if (verb.EndsWith("移到") || verb.EndsWith("移动到"))
                    return position.Success ? [new("move",id,X:int.Parse(position.Groups[1].Value),Y:int.Parse(position.Groups[2].Value))] : null;
                string? color = value switch
                {
                    "红色" => "#E45149", "白色" => "#FFFFFF", "蓝色" => "#325EC2", "绿色" => "#128467",
                    "黑色" => "#161920", "金色" => "#FFD688", "紫色" => "#7450BE",
                    _ => Regex.IsMatch(value,@"^#[\da-fA-F]{6}$") ? value : null
                };
                if (color != null) return [new("color",id,color)];
                if (verb.EndsWith("颜色") || verb.EndsWith("字色") || verb.EndsWith("字号") ||
                    Regex.IsMatch(value,@"[，,。；;]|再把|然后|并且|以及|同时|不要|(?:再|并)(?:点|看|滚|改|检查|核对|设置|放大|缩小)|关联窗口|\d+(号|磅|%)|一点|一些|^(亮|深|浅).+色$")) return null;
                if (value.Length > 0) return [new("text",id,value.Trim('「','」','“','”','"'))];
            }
        }
        var fill = Regex.Match(text,@"^(?:输入|填入|fill)\s+(\d{1,5})[，, ]+(\d{1,5})\s+(.+)$");
        if (fill.Success) return [new("fill",Value:fill.Groups[3].Value,X:int.Parse(fill.Groups[1].Value),Y:int.Parse(fill.Groups[2].Value))];
        var coordinates = Regex.Match(input,@"^(点击|右击|标记|指向|选中|标记窗口|拖动|滚动|长按|后退|前进|click|point|drag|scroll|hold)\s+(\d{1,5})[，, ]+(\d{1,5})(?:[，, ]+(-?\d{1,5}))?(?:[，, ]+(\d{1,5}))?$");
        if (!coordinates.Success) return null;
        int N(int i) => int.TryParse(coordinates.Groups[i].Value,out int n) ? n : 0;
        string op = coordinates.Groups[1].Value switch
        {
            "点击" => "click", "右击" => "right", "标记" or "指向" => "point", "拖动" => "drag",
            "选中" => "select", "标记窗口" => "windowPoint",
            "滚动" => "scroll", "长按" => "hold", "后退" => "back", "前进" => "forward",
            var other => other
        };
        if (op == "drag" && !coordinates.Groups[5].Success) return null;
        return [new(op, X:N(2),Y:N(3),X2:N(4),Y2:N(5))];
    }
}
