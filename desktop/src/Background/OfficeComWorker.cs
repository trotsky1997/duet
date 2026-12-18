using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml;

namespace BackgroundAutomation;

internal abstract class OfficeComWorker : IDisposable
{
    protected object? Application, Item;
    protected string? SourcePath;

    public static void Run(string app)
    {
        using var calls=app=="Word" ? new OfficeCalls() : null;
        using OfficeComWorker worker = app switch
        {
            "PowerPoint" => new PowerPointComWorker(),
            "Word" => new WordComWorker(),
            "Explorer" => new ExplorerComWorker(),
            _ => throw new ArgumentException("Unsupported Office application."),
        };
        using var input = new StreamReader(Console.OpenStandardInput(), Duet.Wire.Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), Duet.Wire.Utf8) { AutoFlush = true };
        try
        {
            while (input.ReadLine() is { } line)
            {
                try
                {
                    using var request = JsonDocument.Parse(line);
                    var root = request.RootElement;
                    string action = RequiredText(root, "action");
                    if (action == "close")
                    {
                        worker.Dispose();
                        output.WriteLine("{\"closed\":true}");
                        return;
                    }
                    output.WriteLine(JsonSerializer.Serialize(worker.Execute(action, root.GetProperty("args"))));
                }
                catch (Exception e)
                {
                    output.WriteLine(JsonSerializer.Serialize(new { error = OfficeCalls.Message(e),
                        retryOfficeOpen = worker.Item == null && e is COMException }));
                }
            }
        }
        catch (IOException) { }
    }

    protected abstract object Execute(string action, JsonElement args);
    protected abstract void CloseItem(object item);
    protected virtual void CloseApplication(object application) { }
    protected virtual void CleanUp() { }

    protected static object Activate(string progId)
    {
        var type = Type.GetTypeFromProgID(progId) ?? throw new InvalidOperationException($"Desktop {progId} is not registered.");
        return Activator.CreateInstance(type) ?? throw new InvalidOperationException($"{progId} could not start.");
    }

    protected static bool ProcessExists(string name)
    {
        var processes = Process.GetProcessesByName(name);
        try { return processes.Length != 0; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    protected void RequireItem()
    {
        if (Item == null) throw new InvalidOperationException("Open an item first.");
    }

    protected static string RequiredText(JsonElement args, string key, int maximum = 262144) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String && value.GetString() is { } text &&
        text.Length <= maximum && !text.Contains('\0')
            ? text : throw new ArgumentException($"Expected string argument {key} with at most {maximum} characters.");

    protected static int PositiveIndex(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number > 0
            ? number : throw new ArgumentException($"Expected a positive integer for {key}.");

    protected static string LocalPath(string path, string extension)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Supply an absolute local {extension} file path.");
        return Path.GetFullPath(path);
    }

    internal static void VerifyPackage(string path, string part, string expectedType)
    {
        using var package = ZipFile.OpenRead(path);
        var types = package.GetEntry("[Content_Types].xml")
            ?? throw new InvalidDataException("The file lacks Office package metadata.");
        using var stream = types.Open();
        using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        bool mainPart = false;
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.GetAttribute("ContentType") is not { } contentType) continue;
            if (contentType.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) ||
                contentType.Contains("macrosheet", StringComparison.OrdinalIgnoreCase) ||
                contentType.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("This automation session opens Office documents without macros.");
            if (xml.LocalName == "Override" && xml.GetAttribute("PartName") == "/" + part && contentType == expectedType)
                mainPart = true;
        }
        if (!mainPart || package.GetEntry(part) == null) throw new InvalidDataException("The file does not match the requested Office format.");
    }

    protected object PublishCopy(JsonElement args, string extension, Action<string> save)
    {
        string path = LocalPath(RequiredText(args, "path"), extension);
        string folder = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The output folder does not exist.");
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException("The output already exists. Choose a new path.");
        string stage = Path.Combine(folder, ".computer-use-" + Guid.NewGuid().ToString("N") + extension);
        try
        {
            save(stage);
            File.Move(stage, path, overwrite: false);
            return new { path, sourcePath = SourcePath, saved = true };
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    protected static void Release(object value) => Marshal.ReleaseComObject(value);

    public void Dispose()
    {
        try
        {
            if (Item is { } item)
            {
                Item = null;
                try { CloseItem(item); }
                finally { Release(item); }
            }
        }
        finally
        {
            try
            {
                if (Application is { } app)
                {
                    Application = null;
                    try { CloseApplication(app); }
                    finally { Release(app); }
                }
            }
            finally { CleanUp(); }
        }
    }
}
