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
        ?? throw new InvalidOperationException(I18n.T("Core.NotFound", id));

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
        "text" => I18n.T("Core.Text", Id), "color" => I18n.T("Core.Color", Id, Value),
        "size" => I18n.T("Core.Size", Id, X), "move" => I18n.T("Core.Move", Id, X, Y),
        "scale" => I18n.T("Core.Scale", Id, X), "page" => I18n.T("Core.Page", X),
        "add" => I18n.T("Core.AddSlide"), "undo" => I18n.T("Core.Undo"),
        "append" => I18n.T("Core.Append"), "cell" => I18n.T("Core.Cell", Id),
        "formula" => I18n.T("Core.Formula", Value), "grid" => I18n.T("Core.Grid", Id),
        "sheet" => I18n.T("Core.Sheet", Value), "locate" => I18n.T("Core.Locate", Value), "recalc" => I18n.T("Core.Recalc"),
        "filter" => Value.Length == 0 ? I18n.T("Core.AllItems") : I18n.T("Core.Filter", Value),
        "up" => I18n.T("Core.Up"), "folder" => I18n.T("Core.Folder"), "open" => I18n.T("Core.Open", Id),
        "switchDoc" => I18n.T("Core.Switch"), "details" => I18n.T("Core.Details", Id),
        "copy" => I18n.T("Core.Copy", Value), "moveFile" => I18n.T("Core.MoveFile", Value), "refresh" => I18n.T("Core.Refresh"),
        "click" => I18n.T("Core.Click", X, Y), "right" => I18n.T("Core.Right", X, Y),
        "scroll" => I18n.T("Core.Scroll", X2), "drag" => I18n.T("Core.Drag", X, Y, X2, Y2),
        "hold" => I18n.T("Core.Hold", X2), "back" => I18n.T("Core.Back"), "forward" => I18n.T("Core.Forward"),
        "fill" => I18n.T("Core.Fill", X, Y, Value),
        "select" => I18n.T("Core.Select", Id), "inspect" => I18n.T("Core.Inspect", Id),
        "point" or "windowPoint" => I18n.T("Core.Point", X, Y), "wait" => I18n.T("Core.Wait", X),
        _ => throw new InvalidOperationException(I18n.T("Core.Unsupported"))
    };

    public void Check(Scene s, string kind)
    {
        if (s.Stale) throw new InvalidOperationException(I18n.T("Core.ObserveAgain"));
        if (Value == null || Value.Length > (Kind == "grid" ? 32000 : 4000) || Value.Contains('\0')) throw new ArgumentException(I18n.T("Core.InvalidText"));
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
            throw new ArgumentException(I18n.T("Core.InvalidAction", Kind));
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
        var target = new Workspace(path == null ? I18n.T("Core.NewPresentation") : Path.GetFileName(path));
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
                if (attach) throw new InvalidOperationException(I18n.T("Core.CreateSlide"));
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
            return new(state, page == action.X, I18n.T("Core.PageNumber", page, state.Pages));
        }
        var reply = await Call("apply", new { slide = before.Page, stamp = before.Stamp, action }, token);
        var next = reply.Deserialize<Scene>(Wire.Json)!;
        page = next.Page;
        return new(next, true, action.Label);
    }

    public Task<JsonElement> Save(string path, CancellationToken token) => Call("save_copy", new { path }, token);

    public void Dispose() => worker.Dispose();
}
