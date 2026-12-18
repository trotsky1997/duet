using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BackgroundAutomation;

namespace Duet;

internal sealed class FolderTarget : ITarget
{
    readonly string root;
    string path,filter="";
    int page=1;
    readonly ComWorkerClient worker;
    public string Kind=>"explorer";
    public string Title=>path;
    public IntPtr Window=>IntPtr.Zero;
    public bool UserOwnsInput=>false;

    public FolderTarget(string folder)
    {
        path=root=Path.TrimEndingDirectorySeparator(ExplorerComWorker.LocalPath(Path.GetFullPath(folder)));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        worker=new ComWorkerClient("Explorer");
    }

    // Query shell views only on demand. No navigation or activation of an Explorer HWND.
    public static async Task<(string Path,long Handle)[]> Windows()
    {
        using var query=new ComWorkerClient("Explorer");
        var reply=await query.SendAsync("windows",new {});
        return reply.GetProperty("windows").EnumerateArray().Where(w=>w.GetProperty("isFileSystem").GetBoolean())
            .Select(w=>(w.GetProperty("path").GetString()!,w.GetProperty("window").GetInt64())).ToArray();
    }

    public static async Task<string?> Selected(long handle,string folder)
    {
        using var query=new ComWorkerClient("Explorer");
        var reply=await query.SendAsync("selection",new {window=handle,limit=1});
        if (!string.Equals(reply.GetProperty("path").GetString(),folder,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(I18n.T("Core.ExplorerMoved"));
        var items=reply.GetProperty("selection").GetProperty("items");
        return items.GetArrayLength()==0 ? null : items[0].GetProperty("Name").GetString();
    }

    string Child(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) ||
            relative.Split('\\','/').Any(part=>part.Length==0 || part is "." or ".." || part!=part.TrimEnd(' ','.') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars())>=0))
            throw new InvalidOperationException(I18n.T("Core.RelativeName"));
        string next=ExplorerComWorker.LocalPath(Path.Combine(path,relative));
        var within=Path.GetRelativePath(root,next);
        if (Path.IsPathRooted(within) || within==".." || within.StartsWith(@"..\",StringComparison.Ordinal))
            throw new InvalidOperationException(I18n.T("Core.OutsideRoot"));
        string cursor=root;
        foreach (var part in within.Split(Path.DirectorySeparatorChar))
        {
            cursor=Path.Combine(cursor,part);
            if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidOperationException(I18n.T("Core.OrdinaryFile"));
        }
        return next;
    }

    async Task<Scene> Read(bool render,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!path.Equals(root,StringComparison.OrdinalIgnoreCase))
        {
            // Revalidate each component before reading a previously visited subfolder.
            string cursor=root;
            foreach (var part in Path.GetRelativePath(root,path).Split(Path.DirectorySeparatorChar))
            {
                cursor=Path.Combine(cursor,part);
                if ((File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidOperationException(I18n.T("Core.Redirected"));
            }
        }
        var data=await worker.SendAsync("list_folder",new {path,offset=(page-1)*OfficePreview.Rows,
            limit=OfficePreview.Rows,name_contains=filter});
        var listing=data.GetProperty("listing");
        int count=listing.GetProperty("total").GetInt32();
        int pages=Math.Max(1,(count+OfficePreview.Rows-1)/OfficePreview.Rows);
        if (page>pages) { page=pages; return await Read(render,token); }
        var items=new List<Element>();
        var revisions=new List<object>();
        foreach(var raw in listing.GetProperty("items").EnumerateArray())
        {
            if (!raw.GetProperty("IsFileSystem").GetBoolean()) continue;
            string name=raw.GetProperty("Name").GetString()!;
            string file=raw.GetProperty("Path").GetString()!;
            if (!string.Equals(Path.Combine(path,name),file,StringComparison.OrdinalIgnoreCase)) continue;
            var info=new FileInfo(file);
            bool dir=(info.Attributes&FileAttributes.Directory)!=0;
            long size=dir || !info.Exists ? 0 : info.Length;
            string detail=dir ? I18n.T("Core.FolderType") : size<1024 ? $"{size} B" : size<1048576 ? $"{size/1024d:0.#} KB" : $"{size/1048576d:0.#} MB";
            revisions.Add(new {name,dir,size,mtime=info.LastWriteTimeUtc.Ticks});
            items.Add(OfficePreview.Row(items.Count+1,name,detail,dir ? "目录" : "文件",items.Count));
        }
        var label=new DirectoryInfo(path).Name+(filter.Length>0 ? I18n.T("Core.FilterLabel", filter) : "");
        string scope=Wire.Fingerprint(new {path,filter,revisions});
        return OfficePreview.Make("explorer",I18n.T("Core.FolderHeading", label, count),label,
            page,pages,items.ToArray(),scope,render);
    }

    public Task<Scene> Observe(CancellationToken token)=>Read(true,token);

    async Task Check(Scene before,CancellationToken token)
    {
        var live=await Read(false,token);
        token.ThrowIfCancellationRequested();
        if (live.Stamp!=before.Stamp) throw new InvalidOperationException(I18n.T("Core.ListingChanged"));
    }

    public async Task<string> Resolve(Scene before,int id,CancellationToken token)
    {
        await Check(before,token);
        return Child(before.Find(id).Name);
    }

    public async Task<Receipt> Apply(Act step,Scene before,CancellationToken token)
    {
        step.Check(before,Kind);
        await Check(before,token);
        var previous=(path,page,filter);
        string label=step.Label;
        try
        {
            switch(step.Kind)
            {
                case "page": page=step.X; break;
                case "filter": filter=step.Value; page=1; break;
                case "up":
                    if (path.Equals(root,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(I18n.T("Core.AtRoot"));
                    path=Directory.GetParent(path)!.FullName;
                    filter=""; page=1; break;
                case "open":
                    string sub=Child(before.Find(step.Id).Name);
                    if (!Directory.Exists(sub)) throw new DirectoryNotFoundException(I18n.T("Core.MissingFolder"));
                    path=sub; filter=""; page=1; label=I18n.T("Core.Entered", Path.GetFileName(sub)); break;
                case "details":
                    var metadata=await worker.SendAsync("get_item",new {path=Child(before.Find(step.Id).Name)});
                    string fields=string.Join(" · ",metadata.GetProperty("properties").EnumerateObject()
                        .Select(p=>p.Name.Replace("System.","")+" "+p.Value));
                    label=before.Find(step.Id).Name+" · "+fields[..Math.Min(fields.Length,700)];
                    break;
                case "copy" or "moveFile":
                    string source=Child(before.Find(step.Id).Name),destination=Child(step.Value);
                    if (!File.Exists(source) || File.Exists(destination) || Directory.Exists(destination))
                        throw new IOException(I18n.T("Core.NoOverwrite"));
                    bool move=step.Kind=="moveFile";
                    long size=new FileInfo(source).Length;
                    token.ThrowIfCancellationRequested();
                    if (!DesktopSession.HasInteractiveDesktop()) throw new InvalidOperationException(I18n.T("Core.NoDesktop"));
                    await worker.SendAsync(move ? "move_file" : "copy_file",new {source,destination});
                    if (!File.Exists(destination) || new FileInfo(destination).Length!=size || File.Exists(source)==move)
                        throw new IOException(I18n.T("Core.TransferFailed"));
                    label=I18n.T(move ? "Core.Moved" : "Core.Copied", step.Value);
                    break;
                default: throw new InvalidOperationException(I18n.T("Core.FolderAction"));
            }
            return new(await Observe(token),true,label);
        }
        catch { (path,page,filter)=previous; throw; }
    }
    public void Dispose()=>worker.Dispose();
}
