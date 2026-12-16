using System;
using System.Collections.Generic;


using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BackgroundAutomation;

namespace Duet;

internal static class Wire
{
    public static readonly Encoding Utf8 = new UTF8Encoding(false);
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Fingerprint(object value) => Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Json)))[..20];

}

internal record Element(int Id, string Name, string? Text, double X, double Y, double W, double H,
    double Size = 0, string Color = "", int ShapeId = 0, string Role = "", bool Visible = true,
    string? Formula = null);

// Id is the current position in Shapes. Only the native pair can survive reordering.
internal record ObjectRef(int SlideId, int ShapeId, string Scope = "")
{
    public static ObjectRef For(Scene scene,Element item) => new(scene.SlideId,item.ShapeId,scene.Scope);
    public Element? Resolve(Scene scene) => !scene.Stale && Scope == scene.Scope && SlideId != 0 && ShapeId != 0 && SlideId == scene.SlideId
        ? scene.Items.FirstOrDefault(item => item.ShapeId == ShapeId && item.Visible) : null;
}

internal record Scene(int Width, int Height, Element[] Items, string Png, string Stamp, int Page = 1,
    int Pages = 1, long Handle = 0, bool Stale = false, int SlideId = 0,
    string Scope = "", string Section = "", string[]? Sheets = null)
{
    public Element Find(int id) => Items.FirstOrDefault(item => item.Id == id)
        ?? throw new InvalidOperationException($"找不到第 {id} 个对象，请刷新。");

    public Element? Hit(int x,int y) => Items.LastOrDefault(i => i.Visible &&
        x >= i.X && x <= i.X+i.W && y >= i.Y && y <= i.Y+i.H);

    public object Describe(ObjectRef? focus = null)
    {
        int? selected = focus?.Resolve(this)?.Id;
        return new { Width, Height, Page, Pages, SlideId, Stamp, Stale, Section, Sheets, selected,
            items = Items.Where((item,index) => index < 80 || item.Id == selected)
                .Select(i => i with { Text = i.Text is { Length: > 400 } t ? t[..400] : i.Text }) };
    }
}

internal record Act(string Kind, int Id = 0, string Value = "", int X = 0, int Y = 0, int X2 = 0, int Y2 = 0)
{
    public bool IsGesture => Kind is "click" or "right" or "scroll" or "drag" or "back" or "forward" or "hold";
    public bool UsesWindow => IsGesture || Kind is "fill" or "windowPoint";
    public bool EditsObject => Kind is "text" or "size" or "color" or "scale" or "move" or "cell" or "formula" or "grid";
    public bool ChangesDocument => EditsObject || Kind is "append" or "add" or "undo";
    public bool TransfersFile => Kind is "copy" or "moveFile";
    public bool ChangesView => Kind is "page" or "sheet" or "locate" or "filter" or "up" or "open" or "folder" or "switchDoc";
    public string Label => Kind switch
    {
        "text" => $"Updating text {Id}", "color" => $"对象 {Id} 字色 {Value}",
        "size" => $"Font size  {X} pt", "move" => $"移动对象 {Id} 到 ({X}, {Y})",
        "scale" => $"缩放对象 {Id} 到 {X}%", "page" => $"查看第 {X} 页",
        "add" => "追加 PowerPoint 幻灯片", "undo" => "撤销上一步",
        "append" => "追加 Word 段落", "cell" => $"修改单元格 {Id}",
        "formula" => $"Formula  {Value}", "grid" => $"从单元格 {Id} 写入区域",
        "sheet" => $"切换工作表 {Value}", "locate" => $"定位 {Value}", "recalc" => "重新计算工作簿",
        "filter" => Value.Length == 0 ? "显示全部条目" : $"筛选 {Value}",
        "up" => "上一级文件夹", "folder" => "Back to Explorer", "open" => $"Opening file {Id}",
        "switchDoc" => "Switching files", "details" => $"读取条目 {Id} 属性",
        "copy" => $"复制到 {Value}", "moveFile" => $"移动或重命名为 {Value}", "refresh" => "刷新当前视图",
        "click" => $"点击 ({X}, {Y})", "right" => $"右击 ({X}, {Y})",
        "scroll" => $"滚动 {X2} 格", "drag" => $"从 ({X}, {Y}) 拖到 ({X2}, {Y2})",
        "hold" => $"长按 {X2} 毫秒", "back" => "鼠标后退", "forward" => "鼠标前进",
        "fill" => $"替换 ({X}, {Y}) 编辑框内容为「{Value}」",
        "select" => $"选中对象 {Id}", "inspect" => $"读取对象 {Id}",
        "point" or "windowPoint" => $"指向 ({X}, {Y})", "wait" => $"等待 {X} 毫秒",
        _ => throw new InvalidOperationException("不支持的动作。")
    };

    public void Check(Scene s, string kind)
    {
        if (s.Stale) throw new InvalidOperationException("画面已过期，请重新观察。");
        if (Value == null || Value.Length > (Kind == "grid" ? 32000 : 4000) || Value.Contains('\0')) throw new ArgumentException("文本无效。");
        bool Inside(int x, int y) => x >= 0 && x < s.Width && y >= 0 && y < s.Height;
        bool valid = Kind switch
        {
            "page" => kind != "window" && X >= 1 && X <= s.Pages,
            "add" => kind == "ppt" && Value.Length > 0,
            "undo" => kind is "ppt" or "word" or "excel",
            "select" or "inspect" => kind != "window" && s.Find(Id).Visible,
            "append" => kind == "word" && !string.IsNullOrWhiteSpace(Value),
            "cell" or "formula" or "grid" => kind == "excel" && s.Find(Id).Role == "单元格" && Value.Length > 0,
            "locate" => kind == "excel" && Value.Length is > 1 and <= 10,
            "sheet" => kind == "excel" && Value.Length is > 0 and <= 31,
            "recalc" => kind == "excel",
            "open" or "details" => kind == "explorer" && s.Find(Id).Visible,
            "copy" or "moveFile" => kind == "explorer" && s.Find(Id).Role == "文件" && Value.Length > 0,
            "up" => kind == "explorer",
            "filter" => kind == "explorer" && Value.Length <= 260,
            "folder" => kind is "word" or "excel" or "ppt",
            "switchDoc" => kind != "window" && X > 0,
            "refresh" => kind != "window",
            "windowPoint" => kind == "window" && Inside(X,Y),
            "text" => kind is "ppt" or "word" or "excel" && s.Find(Id).Text != null && Value.Length > 0,
            "color" => kind is "ppt" or "word" && s.Find(Id).Text != null && System.Text.RegularExpressions.Regex.IsMatch(Value, "^#[0-9a-fA-F]{6}$"),
            "size" => kind is "ppt" or "word" && s.Find(Id).Text != null && X is >= 6 and <= 160,
            "move" => kind == "ppt" && Inside(X, Y) && X + s.Find(Id).W <= s.Width + 1 && Y + s.Find(Id).H <= s.Height + 1,
            "scale" => kind == "ppt" && X is >= 5 and <= 400 &&
                s.Find(Id).X + s.Find(Id).W * X / 100 <= s.Width + 1 &&
                s.Find(Id).Y + s.Find(Id).H * X / 100 <= s.Height + 1,
            "point" => Inside(X, Y), "wait" => X is >= 50 and <= 5000,
            "drag" => Inside(X, Y) && Inside(X2, Y2),
            "scroll" => Inside(X, Y) && X2 is >= -10 and <= 10 and not 0,
            "hold" => Inside(X, Y) && X2 is >= 50 and <= 3000,
            "click" or "right" or "back" or "forward" => Inside(X, Y),
            "fill" => kind == "window" && Inside(X,Y) && Value.Length is > 0 and <= 240 && !Value.Contains('\n') && !Value.Contains('\r'),
            _ => false
        };
        if (!valid || (UsesWindow && kind != "window"))
            throw new ArgumentException($"当前目标不能执行 {Kind}，请检查对象、坐标或参数。");
    }
}

internal record Receipt(Scene State, bool Verified, string Detail);
internal interface ITarget : IDisposable
{
    string Kind { get; }
    string Title { get; }
    IntPtr Window { get; }
    bool UserOwnsInput { get; }
    Task<Scene> Observe(CancellationToken token);
    Task<Receipt> Apply(Act action, Scene before, CancellationToken token);
}

internal interface IDocument : ITarget
{
    Task<JsonElement> Save(string path,CancellationToken token);
}

internal sealed class Workspace : IDocument
{
    readonly ComWorkerClient worker;
    readonly SemaphoreSlim io = new(1);
    int page = 1;
    public string Kind => "ppt";
    public string Title { get; private set; }
    public IntPtr Window { get; private set; }
    public bool UserOwnsInput => Window != IntPtr.Zero && WindowInput.Owned(Window);

    Workspace(string title)
    {
        Title = title;
        worker = new ComWorkerClient("PowerPoint");
    }

    public static async Task<Workspace> Open(string? path = null, bool attach = false)
    {
        try { return await Connect(path,attach); }
        catch (InvalidOperationException error) when (!attach && error.Data.Contains("retryOfficeOpen"))
        {
            // A previous isolated instance can still be winding down. Retry only the initial open.
            await Task.Delay(850);
            return await Connect(path,false);
        }
    }

    static async Task<Workspace> Connect(string? path,bool attach)
    {
        var target = new Workspace(path == null ? "新建演示文稿" : Path.GetFileName(path));
        try
        {
            var info = await target.Call(attach ? "attach" : "open", path == null ? new { } : new { path }, default);
            if (attach)
            {
                target.Title = info.GetProperty("name").GetString()!;
                target.page = info.GetProperty("page").GetInt32();
                target.Window = (IntPtr)info.GetProperty("handle").GetInt64();
            }
            if (info.GetProperty("slideCount").GetInt32() == 0)
            {
                if (attach) throw new InvalidOperationException("请先在该文稿中新建一页。");
                await target.Call("blank",new { },default);
            }
            return target;
        }
        catch { target.Dispose(); throw; }
    }

    async Task<JsonElement> Call(string action, object args, CancellationToken token)
    {
        await io.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            return await worker.SendAsync(action, args);
        }
        finally { io.Release(); }
    }

    public async Task ShowPowerPoint(bool studio=false)
    {
        var reply = await Call("show", new { slide = page,studio },default);
        Window = (IntPtr)reply.GetProperty("handle").GetInt64();
    }

    public async Task<Scene> Observe(CancellationToken token)
    {
        if (Window != IntPtr.Zero)
            page = (await Call("current",new { slide = page },token)).GetProperty("page").GetInt32();
        return (await Call("scene", new { slide = page }, token)).Deserialize<Scene>(Wire.Json)!;
    }

    public async Task<Receipt> Apply(Act action, Scene before, CancellationToken token)
    {
        action.Check(before, Kind);
        if (action.Kind == "page")
        {
            var state = (await Call("go", new { slide = action.X }, token)).Deserialize<Scene>(Wire.Json)!;
            page = state.Page;
            return new(state, page == action.X, $"第 {page} / {state.Pages} 页");
        }
        var reply = await Call("apply", new { slide = before.Page, stamp = before.Stamp, action }, token);
        var next = reply.Deserialize<Scene>(Wire.Json)!;
        page = next.Page;
        return new(next, true, action.Label);
    }

    public Task<JsonElement> Save(string path, CancellationToken token) => Call("save_copy", new { path }, token);

    public void Dispose() => worker.Dispose();
}
