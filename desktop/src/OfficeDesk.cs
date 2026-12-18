using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BackgroundAutomation;

namespace Duet;

internal sealed class ComDocument : IDocument
{
    readonly ComWorkerClient worker;
    readonly SemaphoreSlim io = new(1);
    public string Kind { get; }
    public string Title { get; }
    public IntPtr Window { get; private set; }
    public bool UserOwnsInput => Window != IntPtr.Zero && WindowInput.Owned(Window);
    public async Task<IntPtr> Display(bool studio = false)
    {
        var response=await Call("display", new { studio }, default);
        return Window=(IntPtr)response.GetProperty("handle").GetInt64();
    }
    public Task<JsonElement> Seed() => Call("sample",new {},default);

    ComDocument(string kind,string? path)
    {
        Kind=kind;
        Title=path!=null ? Path.GetFileName(path) : kind=="word" ? I18n.T("Core.NewDocument") : I18n.T("Core.NewWorkbook");
        worker=new ComWorkerClient(kind=="word" ? "Word" : "Excel");
    }

    public static async Task<ComDocument> Open(string kind,string? path,CancellationToken token,bool live=false)
    {
        var doc=new ComDocument(kind,path);
        try
        {
            if (kind=="excel") await doc.Call("initialize",new {},token);
            await doc.Call("open",path==null ? new {live} : new {path,live},token);
            return doc;
        }
        catch { doc.Dispose(); throw; }
    }

    async Task<JsonElement> Call(string op,object args,CancellationToken token)
    {
        await io.WaitAsync(token);
        try { token.ThrowIfCancellationRequested(); return await worker.SendAsync(op,args); }
        finally { io.Release(); }
    }

    public async Task<Scene> Observe(CancellationToken token) =>
        (await Call("scene",new {},token)).Deserialize<Scene>(Wire.Json)!;

    public async Task<Receipt> Apply(Act action,Scene before,CancellationToken token)
    {
        action.Check(before,Kind);
        var next=(await Call("apply",new {action,stamp=before.Stamp},token)).Deserialize<Scene>(Wire.Json)!;
        string label=action.Label;
        if (action.EditsObject)
        {
            var item=next.Find(action.Id);
            label=action.Kind switch
            {
                "size" => I18n.T("Core.Font", item.Name, item.Size),
                "color" => $"{item.Name} · {item.Color}",
                "grid" => I18n.T("Core.GridWritten", item.Name),
                _ => $"{item.Name} · {item.Text?[..Math.Min(item.Text.Length,128)]}"
            };
        }
        if (action.Kind=="locate") label=I18n.T("Core.Located", action.Value, next.Section);
        return new(next,true,label);
    }

    public Task<JsonElement> Save(string path,CancellationToken token) => Call("save_copy",new {path},token);
    public void Dispose()=>worker.Dispose();
}

// All documents reached through a chosen folder share one Duplex instance and one
// optional CU window. Opening a document never replaces the model or the writer.
internal sealed class OfficeDesk : ITarget
{
    sealed class Slot(string path,IDocument doc)
    {
        public string Path { get; }=path;
        public IDocument Doc { get; }=doc;
        public bool Dirty;
        public string Key { get; }=Guid.NewGuid().ToString("N");
    }

    readonly object gate=new();
    readonly List<Slot> documents=[];
    volatile FolderTarget? browser;
    volatile Slot? active;
    bool closed;
    public IDocument? Document => active?.Doc;
    ITarget Current => (ITarget?)Document ?? browser!;
    public string Kind=>Current.Kind;
    public string Title=>Current.Title;
    public IntPtr Window=>Current.Window;
    public bool UserOwnsInput=>Current.UserOwnsInput;
    public bool HasFolder=>browser!=null;
    public bool Unsaved { get { lock(gate) return documents.Any(s=>s.Dirty && (s.Doc.Window==IntPtr.Zero || s.Doc is ComDocument)); } }
    public IDocument[] OpenDocuments { get { lock(gate) return documents.Select(s=>s.Doc).ToArray(); } }
    public string[] OpenNames { get { lock(gate) return documents.Select(s=>s.Doc.Title+(s.Dirty ? " *" : "")).ToArray(); } }
    public string Extension=>Kind switch { "word"=>".docx","excel"=>".xlsx","ppt"=>".pptx",_=>"" };
    public static string AppName(string kind)=>kind switch
    {
        "word"=>"Word","excel"=>"Excel","ppt"=>"PowerPoint","explorer"=>I18n.T("Core.Explorer"),_=>I18n.T("Core.Window")
    };

    OfficeDesk(FolderTarget? folder)=>browser=folder;
    internal NativeFolder? FolderView {get;private set;}
    internal Scene? Brief {get;private set;}
    internal int BriefIndex {get;private set;}
    public IntPtr ViewHandle => Document?.Window ?? FolderView?.Handle ?? IntPtr.Zero;
    bool recording, live, backgroundSample;
    public bool Live => live;
    public static async Task<OfficeDesk> Project(string path,bool studio,bool sample,bool showWindows=true)
    {
        var desk=new OfficeDesk(new FolderTarget(path)){live=true,recording=studio,backgroundSample=!showWindows};
        try{
            if(showWindows)desk.FolderView=await NativeFolder.Open(path,studio);
            // Only the bundled project has two known, explicitly scoped local drafts.
            if(sample){
                foreach(var name in new[]{I18n.WorkbookName, I18n.DeckName}){
                    string full=Path.Combine(path,name);
                    var doc=await OpenDocument(full,null,false,default);
                    desk.documents.Add(new Slot(full,doc));
                    if(doc is Workspace){
                        desk.Brief=await doc.Observe(default);
                        desk.BriefIndex=desk.documents.Count;
                    }
                }
            }
            return desk;
        }catch{desk.Dispose(); throw;}
    }

    // Start with a private native document. Custom files still go through the
    // same package checks and read-only source handling as in the compact panel.
    public static async Task<OfficeDesk> Native(string source,bool studio=false)
    {
        var desk=new OfficeDesk(null){live=true,recording=studio};
        try{
            bool fresh=source is "word" or "excel" or "ppt";
            string? path=fresh?null:Path.GetFullPath(source);
            string kind=fresh?source:Path.GetExtension(source).ToLowerInvariant() switch{
                ".docx"=>"word",".xlsx"=>"excel",".pptx"=>"ppt",_=>throw new InvalidOperationException(I18n.T("Core.ChooseFile"))};
            IDocument doc=kind=="ppt"?await Workspace.Open(path):await ComDocument.Open(kind,path,default,true);
            desk.active=new Slot(path??"",doc);
            desk.documents.Add(desk.active);
            if(doc is ComDocument c)await c.Display(studio);
            else await ((Workspace)doc).ShowPowerPoint(studio);
            return desk;
        }catch{desk.Dispose(); throw;}
    }

    public static async Task<OfficeDesk> Open(string? source=null,bool attach=false)
    {
        if (source is not (null or "word" or "excel" or "ppt") && Directory.Exists(source))
            return new OfficeDesk(new FolderTarget(source));
        string? path=source is null or "word" or "excel" or "ppt" ? null : Path.GetFullPath(source);
        var desk=new OfficeDesk(null);
        var doc=await OpenDocument(path,path==null ? source ?? "ppt" : null,attach,default);
        desk.active=new Slot(path??"",doc);
        desk.documents.Add(desk.active);
        return desk;
    }

    // This entry point only accepts a source picked by the operator in the panel.
    // It is deliberately separate from model actions, which can only open listed items.
    public async Task<Scene> AddSource(string source,CancellationToken token)
    {
        if (Path.IsPathFullyQualified(source) && Directory.Exists(source))
        {
            var next=new FolderTarget(source);
            try
            {
                var scene=await next.Observe(token);
                FolderTarget? old;
                lock(gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (closed) throw new OperationCanceledException();
                    old=browser;
                    browser=next;
                    active=null;
                }
                old?.Dispose();
                return scene;
            }
            catch { next.Dispose(); throw; }
        }
        bool fresh=source is "word" or "excel" or "ppt";
        if (!fresh)
        {
            Slot? prior;
            lock(gate) prior=documents.FirstOrDefault(d=>d.Path.Equals(source,StringComparison.OrdinalIgnoreCase));
            if (prior!=null) return (await SwitchTo(prior,token)).State;
        }
        var doc=await OpenDocument(fresh?null:source,fresh?source:null,false,token);
        try { return (await SwitchTo(new Slot(fresh ? "" : source,doc),token)).State; }
        catch { doc.Dispose(); throw; }
    }

    static async Task<IDocument> OpenDocument(string? path,string? kind,bool attach,CancellationToken token)
    {
        kind??=Path.GetExtension(path!)!.ToLowerInvariant() switch
        {
            ".docx"=>"word",".xlsx"=>"excel",".pptx"=>"ppt",
            _=>throw new InvalidOperationException(I18n.T("Core.UnsupportedFile"))
        };
        token.ThrowIfCancellationRequested();
        return kind=="ppt" ? await Workspace.Open(path,attach) : await ComDocument.Open(kind,path,token);
    }

    static Scene Bind(Slot? slot,Scene frame) => slot==null ? frame : frame with { Scope=slot.Key+"/"+frame.Scope };

    public async Task<Scene> Observe(CancellationToken token)
    {
        var slot=active;
        return Bind(slot,await Current.Observe(token));
    }

    async Task<Receipt> SwitchTo(Slot? slot,CancellationToken token)
    {
        ITarget next=(ITarget?)slot?.Doc ?? browser ?? throw new InvalidOperationException(I18n.T("Core.NoFolder"));
        if(live && !backgroundSample && slot!=null){
            token.ThrowIfCancellationRequested();
            FolderView?.Select(slot.Path);
            if(slot.Doc.Window==IntPtr.Zero){
                if(slot.Doc is ComDocument c)await c.Display(recording);
                else if(slot.Doc is Workspace w)await w.ShowPowerPoint(recording);
            }
        }
        var frame=await next.Observe(token);
        lock(gate)
        {
            token.ThrowIfCancellationRequested();
            if (closed) throw new OperationCanceledException();
            if (slot!=null && !documents.Contains(slot)) documents.Add(slot);
            active=slot;
        }
        return new(Bind(slot,frame),true,I18n.T("Core.Switched", AppName(next.Kind), next.Title));
    }

    public async Task<Receipt> Apply(Act action,Scene before,CancellationToken token)
    {
        action.Check(before,Kind);
        if (action.Kind=="refresh") return new(await Observe(token),true,I18n.T("Core.Refreshed"));
        if (action.Kind=="folder") return await SwitchTo(null,token);
        if (action.Kind=="switchDoc")
        {
            Slot slot;
            lock(gate) slot=documents.ElementAtOrDefault(action.X-1) ?? throw new InvalidOperationException(I18n.T("Core.MissingCopy"));
            var switched=await SwitchTo(slot,token);
            if(action.Value.Length>0 && switched.State.Stamp!=action.Value)
                throw new InvalidOperationException(I18n.T("Core.DeckChanged"));
            return switched;
        }
        if (action.Kind=="open" && before.Find(action.Id).Role=="文件")
        {
            var path=await browser!.Resolve(before,action.Id,token);
            Slot? existing;
            lock(gate) existing=documents.FirstOrDefault(s=>s.Path.Equals(path,StringComparison.OrdinalIgnoreCase));
            if (existing!=null) return await SwitchTo(existing,token);
            var doc=live&&Path.GetExtension(path).Equals(".docx",StringComparison.OrdinalIgnoreCase)
                ? await ComDocument.Open("word",path,token,true) : await OpenDocument(path,null,false,token);
            try { return await SwitchTo(new Slot(path,doc),token); }
            catch { doc.Dispose(); throw; }
        }
        if (action.Kind=="moveFile")
        {
            var path=await browser!.Resolve(before,action.Id,token);
            lock(gate) if (documents.Any(s=>s.Path.Equals(path,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(I18n.T("Core.AlreadyOpen"));
        }
        var current=active;
        if (current!=null && action.ChangesDocument)
        {
            // A COM call that throws after mutation may still have changed the draft.
            lock(gate) current.Dirty=true;
        }
        var result=await Current.Apply(action,before,token);
        return result with { State=Bind(current,result.State) };
    }

    public async Task<JsonElement> Save(string path,CancellationToken token)
    {
        var current=active ?? throw new InvalidOperationException(I18n.T("Core.SelectCopy"));
        var result=await current.Doc.Save(path,token);
        lock(gate) current.Dirty=false;
        return result;
    }

    public void Dispose()
    {
        Slot[] slots;
        lock(gate)
        {
            if (closed) return;
            closed=true;
            slots=documents.ToArray();
        }
        foreach(var slot in slots) slot.Doc.Dispose();
        FolderView?.Dispose();
        browser?.Dispose();
    }
}
