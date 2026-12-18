using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BackgroundAutomation;

internal sealed partial class WordComWorker : OfficeComWorker
{
    string? scratch;

    protected override object Execute(string action, JsonElement args)
    {
        if (action == "open") return Open(args);
        RequireItem();
        return action switch
        {
            "read" => new { text = WithContent(content => Normalize((string)((dynamic)content).Text)) },
            "write" => Write(args),
            "save_copy" => PublishCopy(args, ".docx", Save),
            "scene" => Snapshot(),
            "display" => DisplayOffice(args),
            "apply" => Edit(args),
            _ => throw new ArgumentException("Unknown Word action."),
        };
    }

    object Open(JsonElement args)
    {
        if (Application != null) throw new InvalidOperationException("A Word session is already open.");
        SourcePath = args.TryGetProperty("path", out _) ? LocalPath(RequiredText(args, "path"), ".docx") : null;
        if (SourcePath != null) VerifyPackage(SourcePath, "word/document.xml",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");

        int[] existing = WordProcessIds();
        var candidate = Activate("Word.Application");
        try
        {
            dynamic app = candidate;
            object documents = app.Documents;
            try
            {
                dynamic collection = documents;
                int[] started = WordProcessIds().Except(existing).ToArray();
                if (started.Length != 1 || (bool)app.Visible || (int)collection.Count != 0)
                    throw new InvalidOperationException("Word did not provide a separate hidden instance.");
                Application = candidate;
                app.DisplayAlerts = 0;
                app.AutomationSecurity = 3;
                bool live=args.TryGetProperty("live",out var flag) && flag.GetBoolean();
                Item = SourcePath == null ? collection.Add(Visible: live) :
                    collection.Open(SourcePath, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false,
                        PasswordDocument: "", WritePasswordDocument: "", Visible: live, NoEncodingDialog: true);
                bool readOnly = ((dynamic)Item).ReadOnly;
                if (SourcePath != null && !readOnly) throw new InvalidOperationException("Word did not open the source read-only.");
                return new { version = (string)app.Version, pid = started[0], sourcePath = SourcePath,
                    openedReadOnly = readOnly, applicationVisible = (bool)app.Visible };
            }
            finally { Release(documents); }
        }
        finally { if (Application != candidate) Release(candidate); }
    }

    object Write(JsonElement args)
    {
        string text = RequiredText(args, "text").ReplaceLineEndings("\r");
        string mode = args.TryGetProperty("mode", out _) ? RequiredText(args, "mode") : "append";
        return WithContent(content =>
        {
            dynamic range = content;
            if (mode == "replace_body") range.Text = text;
            else if (mode == "append")
            {
                int end = range.End;
                int start = range.Start;
                range.SetRange(end - 1, end - 1);
                range.InsertAfter((end - start > 1 && text.Length != 0 ? "\r" : "") + text);
            }
            else throw new ArgumentException("Choose append or replace_body.");
            return new { mode, updated = true };
        });
    }

    T WithContent<T>(Func<object, T> action)
    {
        object content = ((dynamic)Item!).Content;
        try { return action(content); }
        finally { Release(content); }
    }

    void Save(string stage)
    {
        dynamic doc = Item!;
        if (scratch == null)
        {
            scratch = Path.Combine(Path.GetTempPath(), "computer-use-" + Guid.NewGuid().ToString("N") + ".docx");
            doc.SaveAs2(scratch, FileFormat: 12, AddToRecentFiles: false);
        }
        else if (string.Equals((string)doc.FullName, scratch, StringComparison.OrdinalIgnoreCase)) doc.Save();
        else doc.SaveAs2(scratch, FileFormat: 12, AddToRecentFiles: false);
        File.Copy(scratch, stage, overwrite: false);
    }

    static int[] WordProcessIds()
    {
        var processes = Process.GetProcessesByName("WINWORD");
        try { return processes.Select(process => process.Id).ToArray(); }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    static string Normalize(string text) => (text.EndsWith('\r') ? text[..^1] : text).ReplaceLineEndings("\n");

    protected override void CloseItem(object item) { if (!handedToUser) ((dynamic)item).Close(0); }
    protected override void CloseApplication(object application)
    {
        object documents = ((dynamic)application).Documents;
        try { if ((int)((dynamic)documents).Count == 0) ((dynamic)application).Quit(0); }
        finally { Release(documents); }
    }
    protected override void CleanUp() { if (scratch != null && !handedToUser) File.Delete(scratch); }
}
