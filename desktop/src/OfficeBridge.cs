using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Duet;

// The stdio host owns a separate Office workspace for each connection.
internal sealed class OfficeBridge(string? source) : IDisposable
{
    static readonly string[] Protocols = ["2025-11-25","2025-06-18","2025-03-26","2024-11-05"];
    readonly Queue<string> events = new();
    Duplex? session;

    static object Tool(string name,string description,string? field = null)
    {
        var properties = new Dictionary<string,object>();
        if (field != null) properties[field] = new { type = "string",minLength = 1,maxLength = 4000 };
        return new { name,description,inputSchema = new { type="object", properties,
            required = properties.Keys.ToArray(),additionalProperties = false } };
    }
    static readonly object[] Tools =
    [
        Tool("duet_state","Read the current Word, Excel, PowerPoint or Explorer view, object IDs, pending activity and replies."),
        Tool("duet_preview","Return the current Office or Explorer view as a PNG."),
        Tool("duet_request","Submit an instruction or question asynchronously. Poll duet_state. Free-form requests use the local Codex login and may include a preview.","text"),
        Tool("duet_control","Immediately pause, resume or stop. After explicit user approval for the displayed operation use confirm <approvalId>.","command"),
        Tool("duet_save_copy","Save the active idle working copy to a new absolute local .docx, .xlsx or .pptx path. Never overwrites.","path")
    ];

    async Task<Duplex> Open()
    {
        if (session != null) return session;
        var desk = await OfficeDesk.Open(source);
        try { session = new Duplex(desk,await desk.Observe(default)); }
        catch { desk.Dispose(); throw; }
        session.Message += (role,text) =>
        {
            lock (events)
            {
                events.Enqueue(role + " · " + text);
                if (events.Count > 12) events.Dequeue();
            }
        };
        return session;
    }

    static string Field(JsonElement args,string field)
    {
        string? value = args.GetProperty(field).GetString();
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4000) throw new ArgumentException("Invalid " + field);
        return value;
    }

    async Task<object> Call(JsonElement parameters)
    {
        try
        {
            var name = parameters.GetProperty("name").GetString();
            parameters.TryGetProperty("arguments",out var args);
            var current = await Open();
            switch (name)
            {
                case "duet_request":
                    _ = current.Submit(Field(args,"text"));
                    break;
                case "duet_control":
                    switch (Field(args,"command"))
                    {
                        case "stop": current.Stop(); break;
                        case "pause": current.Pause(); break;
                        case "resume": current.Resume(); break;
                        case var cmd when cmd.StartsWith("confirm ",StringComparison.Ordinal):
                            current.Confirm(cmd[8..]); break;
                        default: throw new ArgumentException("Expected pause, resume, stop or confirm <approvalId>.");
                    }
                    break;
                case "duet_save_copy":
                    if (current.State is { Running:true } or { Thinking:true } || current.Committing)
                        throw new InvalidOperationException(I18n.T("Core.SaveWait"));
                    var saved = await ((OfficeDesk)current.Target).Save(Field(args,"path"),default);
                    return new { content = new[] { new { type = "text",text = saved.GetRawText() } }, isError=false };
                case "duet_preview":
                    return new { content = new[] { new { type = "image",mimeType = "image/png",data = current.State.Scene.Png } },isError=false };
                case "duet_state": break;
                default: throw new ArgumentException("Unknown tool.");
            }
            var state = current.State;
            string[] recent;
            lock (events) recent = events.ToArray();
            var desk=(OfficeDesk)current.Target;
            var result = new { state.Version,state.Thinking,state.Running,state.Paused,state.Status,state.Completed,
                state.Approval,state.ApprovalId,target=desk.Kind,desk.Title,desk.HasFolder,desk.Unsaved,opened=desk.OpenNames,
                submitting = current.Committing,slide = state.Scene.Describe(state.Selection), recent };
            return new { content = new[] { new { type = "text",text = JsonSerializer.Serialize(result,Wire.Json) } },
                structuredContent = result,isError=false };
        }
        catch (Exception e) { return new { content = new[] { new { type="text",text=e.Message } },isError=true }; }
    }

    public static async Task Run(string? source)
    {
        using var bridge = new OfficeBridge(source);
        using var input = new StreamReader(Console.OpenStandardInput(),Wire.Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(),Wire.Utf8) { AutoFlush = true };
        while (await input.ReadLineAsync() is { } line)
        {
            JsonElement? id = null;
            object reply;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("id",out var key)) continue;
                id = key.Clone();
                root.TryGetProperty("params",out var parameters);
                string? method = root.GetProperty("method").GetString();
                object result = method switch
                {
                    "initialize" => new
                    {
                        protocolVersion = Protocols.FirstOrDefault(v => parameters.GetProperty("protocolVersion").GetString() == v) ?? Protocols[0],
                        capabilities = new { tools = new { } },serverInfo = new { name="duet-office",version="0.3.0" }
                    },
                    "tools/list" => new { tools = Tools },
                    "tools/call" => await bridge.Call(parameters),
                    "ping" => new { },
                    _ => throw new NotSupportedException("Unknown method.")
                };
                reply = new { jsonrpc="2.0",id,result };
            }
            catch (Exception e)
            {
                int code = e is JsonException ? -32700 : e is NotSupportedException ? -32601 : -32602;
                reply = new { jsonrpc="2.0",id,error = new { code,message=e.Message } };
            }
            await output.WriteLineAsync(JsonSerializer.Serialize(reply,Wire.Json));
        }
    }
    public void Dispose() => session?.Dispose();
}
