using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace BackgroundAutomation;

internal sealed class ExplorerComWorker : OfficeComWorker
{
    internal const string ApplicationName = "File Explorer";
    static readonly string[] MetadataNames =
    [
        "System.Size", "System.DateCreated", "System.DateModified", "System.ItemTypeText",
        "System.Title", "System.Author", "System.Keywords", "System.Image.Dimensions", "System.Media.Duration",
    ];

    protected override void CloseItem(object item) { }

    protected override object Execute(string action, JsonElement args)
    {
        if (action is "copy_file" or "move_file")
            return TransferFile(args, move: action == "move_file");
        var type = Type.GetTypeFromProgID("Shell.Application") ??
            throw new InvalidOperationException("Windows Shell automation is unavailable.");
        object shell = Activator.CreateInstance(type) ??
            throw new InvalidOperationException("Windows Shell automation could not start.");
        try
        {
            return action switch
            {
                "windows" => ReadWindows(shell, args, selection: false),
                "selection" => ReadWindows(shell, args, selection: true),
                "list_folder" => ListFolder(shell, args),
                "get_item" => GetItem(shell, args),
                _ => throw new ArgumentException("Unknown File Explorer action."),
            };
        }
        finally { Release(shell); }
    }

    static object ReadWindows(object shell, JsonElement args, bool selection)
    {
        long requested = 0;
        if (selection && (!args.TryGetProperty("window", out var handle) || handle.ValueKind != JsonValueKind.Number ||
            !handle.TryGetInt64(out requested) || requested <= 0))
            throw new ArgumentException("Supply a window handle from explorer_com_windows.");
        var page = selection ? ReadPage(args) : default;
        object windows = ((dynamic)shell).Windows();
        try
        {
            var views = new List<object>();
            object? chosen = null;
            int count = (int)((dynamic)windows).Count;
            for (int index = 0; index < count; index++)
            {
                object? window = null;
                object? document = null;
                try
                {
                    window = ((dynamic)windows).Item(index);
                    if (window == null) continue;
                    string? executable = ((dynamic)window).FullName;
                    if (!string.Equals(Path.GetFileName(executable), "explorer.exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    long id = Convert.ToInt64((object)((dynamic)window).HWND, CultureInfo.InvariantCulture);
                    if (id <= 0 || selection && requested != id) continue;
                    document = ((dynamic)window).Document;
                    if (document == null) continue;
                    var folder = WindowFolder(document);
                    if (!selection)
                    {
                        views.Add(new { window = id, path = folder.Path, name = folder.DisplayName, isFileSystem = folder.IsFileSystem });
                        continue;
                    }
                    if (chosen != null)
                        throw new InvalidOperationException("Windows exposed multiple Explorer views for this handle. Read the folder by its path instead.");
                    object items = ((dynamic)document).SelectedItems();
                    try { chosen = new { window = id, path = folder.Path, selection = ReadItems(items, page) }; }
                    finally { Release(items); }
                }
                catch (COMException) when (!selection)
                {
                    // Explorer may close or navigate a view while the collection is being read.
                }
                finally
                {
                    Release(document);
                    Release(window);
                }
            }
            if (!selection) return new { windows = views };
            return chosen ?? throw new InvalidOperationException("The File Explorer view is unavailable. Refresh explorer_com_windows and choose its current handle.");
        }
        finally { Release(windows); }
    }

    static Entry WindowFolder(object document)
    {
        object folder = ((dynamic)document).Folder;
        try
        {
            object item = ((dynamic)folder).Self;
            try { return Describe(item); }
            finally { Release(item); }
        }
        finally { Release(folder); }
    }

    static object ListFolder(object shell, JsonElement args)
    {
        string path = LocalPath(ReadText(args, "path"));
        var page = ReadPage(args);
        string filter = args.TryGetProperty("name_contains", out _) ? ReadText(args, "name_contains", 260, allowEmpty: true) : "";
        object folder = OpenFolder(shell, path);
        try
        {
            object items = ((dynamic)folder).Items();
            try { return new { path, listing = ReadItems(items, page, filter) }; }
            finally { Release(items); }
        }
        finally { Release(folder); }
    }

    static object GetItem(object shell, JsonElement args)
    {
        string path = Path.TrimEndingDirectorySeparator(LocalPath(ReadText(args, "path")));
        string? parent = Path.GetDirectoryName(path);
        object folder = OpenFolder(shell, parent ?? path);
        try
        {
            object? item = parent == null ? ((dynamic)folder).Self : ((dynamic)folder).ParseName(Path.GetFileName(path));
            if (item == null) throw new FileNotFoundException("Windows Shell could not find the item.", path);
            try
            {
                var entry = Describe(item);
                if (!entry.IsFileSystem || !string.Equals(path, entry.Path, StringComparison.OrdinalIgnoreCase))
                    throw new FileNotFoundException("Windows Shell did not resolve the exact filesystem path.", path);
                var properties = new Dictionary<string, object>();
                foreach (string name in MetadataNames)
                {
                    object? value;
                    try { value = ((dynamic)item).ExtendedProperty(name); }
                    catch (COMException) { continue; }
                    if (value is string { Length: > 0 } or string[] { Length: > 0 } or DateTime or
                        byte or short or int or long or ushort or uint or ulong)
                        properties.Add(name, value);
                }
                return new { item = entry, properties };
            }
            finally { Release(item); }
        }
        finally { Release(folder); }
    }

    static object OpenFolder(object shell, string path)
    {
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException($"The folder does not exist or cannot be accessed: {path}");
        return (object?)((dynamic)shell).NameSpace(path) ??
            throw new InvalidOperationException($"Windows Shell could not open the folder: {path}");
    }

    sealed record Entry(string Name, string DisplayName, string Path, bool IsFolder, bool IsFileSystem);
    readonly record struct Page(int Offset, int Limit);

    static Entry Describe(object item)
    {
        string path = ((dynamic)item).Path;
        string display = ((dynamic)item).Name;
        bool fileSystem = ((dynamic)item).IsFileSystem;
        string leaf = fileSystem ? Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) : "";
        return new Entry(leaf.Length == 0 ? display : leaf, display, path, ((dynamic)item).IsFolder, fileSystem);
    }

    static object ReadItems(object items, Page page, string filter = "")
    {
        var found = new List<Entry>();
        int count = (int)((dynamic)items).Count;
        for (int index = 0; index < count; index++)
        {
            object? item = ((dynamic)items).Item(index);
            if (item == null) continue;
            try
            {
                var entry = Describe(item);
                if (entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) found.Add(entry);
            }
            finally { Release(item); }
        }
        var entries = found.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal).Skip(page.Offset).Take(page.Limit).ToArray();
        long end = (long)page.Offset + entries.Length;
        int? nextOffset = end < found.Count ? (int)end : null;
        return new { items = entries, total = found.Count, nextOffset };
    }

    static Page ReadPage(JsonElement args) => new(
        ReadInt(args, "offset", 0, 0, int.MaxValue), ReadInt(args, "limit", 50, 1, 200));

    static int ReadInt(JsonElement args, string key, int defaultValue, int min, int max)
    {
        if (!args.TryGetProperty(key, out var value)) return defaultValue;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= min && number <= max)
            return number;
        throw new ArgumentException($"Supply an integer from {min} to {max} for {key}.");
    }

    static string ReadText(JsonElement args, string key, int maximum = 32767, bool allowEmpty = false) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is { } text && (allowEmpty || !string.IsNullOrWhiteSpace(text)) &&
        text.Length <= maximum && !text.Contains('\0')
            ? text : throw new ArgumentException($"Supply a string for {key} with at most {maximum} characters.");

    internal static string LocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(path)?.Length != 3 || path[1] != ':' ||
            path.AsSpan(2).ContainsAny(':', '*', '?') || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            throw new ArgumentException("Supply an absolute Windows drive path without wildcards or alternate data streams.");
        return Path.GetFullPath(path);
    }

    static object TransferFile(JsonElement args, bool move)
    {
        string source = LocalPath(ReadText(args, "source"));
        string destination = LocalPath(ReadText(args, "destination"));
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a destination different from the source.");
        var attributes = File.GetAttributes(source);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new ArgumentException("Supply a regular source file. Folder and reparse-point transfers are unavailable.");
        string? parent = Path.GetDirectoryName(destination);
        if (parent == null || !Directory.Exists(parent)) throw new DirectoryNotFoundException("The destination folder must already exist.");
        if (Path.GetFileName(destination).Length == 0) throw new ArgumentException("Include the file name in destination.");
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new IOException("The destination already exists. Choose an unused file path.");

        if (move)
        {
            // The final name must be claimed without overwrite, including when another writer races this request.
            File.Move(source, destination, overwrite: false);
            if (!File.Exists(destination) || File.Exists(source))
                throw new IOException("The move could not be verified. Check both paths before trying again.");
        }
        else
        {
            ShellFileCopy.Copy(source, destination, parent);
        }
        return new { source, destination, copied = !move, moved = move };
    }

    new static void Release(object? item)
    {
        if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
    }
}
