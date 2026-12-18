using I18n = Duet.I18n;
using System.Collections.Generic;
using System.Drawing;
using System.Text.Json;
using Duet;

namespace BackgroundAutomation;

internal sealed partial class WordComWorker
{
    int page = 1;
    readonly Stack<(int Page,string Before,int AfterPage,string After)> edits = new();

    int Count()
    {
        object paragraphs = ((dynamic)Item!).Paragraphs;
        try { return (int)((dynamic)paragraphs).Count; }
        finally { Release(paragraphs); }
    }

    T Paragraph<T>(int number,Func<object,bool,T> read)
    {
        object paragraphs = ((dynamic)Item!).Paragraphs;
        try
        {
            object paragraph = ((dynamic)paragraphs)[number];
            try
            {
                object range = ((dynamic)paragraph).Range;
                try
                {
                    dynamic r = range;
                    string text = (string?)r.Text ?? "";
                    bool tableEnd = text.EndsWith('\a');
                    int tail = tableEnd ? 2 : text.EndsWith('\r') ? 1 : 0;
                    if (tail > 0) r.End = Math.Max((int)r.Start,(int)r.End-tail);
                    return read(range,tableEnd);
                }
                finally { Release(range); }
            }
            finally { Release(paragraph); }
        }
        finally { Release(paragraphs); }
    }

    static string Hex(int color) => color < 0 || color == 9999999 ? "" :
        $"#{color&255:X2}{color>>8&255:X2}{color>>16&255:X2}";

    Scene Snapshot(bool render = true)
    {
        int count = Count();
        int pages = Math.Max(1,(count+OfficePreview.Rows-1)/OfficePreview.Rows);
        page = Math.Clamp(page,1,pages);
        var items = new List<Element>();
        int start = (page-1)*OfficePreview.Rows+1;
        for (int i=start;i<=Math.Min(count,start+OfficePreview.Rows-1);i++)
        {
            items.Add(Paragraph(i,(range,tableEnd) =>
            {
                dynamic r = range;
                string value = ((string?)r.Text ?? "").ReplaceLineEndings("\n");
                object font = r.Font;
                try
                {
                    double size = (float)((dynamic)font).Size;
                    int color = (int)((dynamic)font).Color;
                    return OfficePreview.Row(i,I18n.T("Core.Paragraph", i),value,tableEnd ? "表格边界" : "段落",i-start,
                        size is > 0 and <= 1638 ? size : 0,Hex(color));
                }
                finally { Release(font); }
            }));
        }
        return OfficePreview.Make("word",I18n.T("Core.WordHeading", count),I18n.T("Core.Body"),page,pages,
            items.ToArray(),"word",render,revision:count.ToString());
    }

    Scene Edit(JsonElement args)
    {
        var step = args.GetProperty("action").Deserialize<Act>(Wire.Json)!;
        var before = Snapshot(false);
        if (before.Stamp != RequiredText(args,"stamp")) throw new InvalidOperationException(I18n.T("Core.WordChanged"));
        step.Check(before,"word");
        if (step.Kind == "page") { page=step.X; return Snapshot(); }
        if (!DesktopSession.HasInteractiveDesktop()) throw new InvalidOperationException(I18n.T("Core.NoDesktop"));
        if (step.Kind == "undo")
        {
            if (!edits.TryPeek(out var last) || last.AfterPage != page || last.After != before.Stamp)
                throw new InvalidOperationException(I18n.T("Core.WordUndoGroup"));
            if (!(bool)((dynamic)Item!).Undo(1)) throw new InvalidOperationException(I18n.T("Core.WordNoUndo"));
            page=last.Page;
            var restored=Snapshot();
            if (restored.Stamp != last.Before)
            {
                edits.Clear();
                throw new InvalidOperationException(I18n.T("Core.WordUndoCheck"));
            }
            edits.Pop();
            return restored;
        }
        string? expected = null;
        if (step.Kind == "append")
        {
            var original = WithContent(body => Normalize((string)((dynamic)body).Text));
            var text = step.Value.ReplaceLineEndings("\n");
            expected = original + (original.Length == 0 ? "" : "\n") + text;
            Write(JsonSerializer.SerializeToElement(new { text }));
            page=(Count()-1)/OfficePreview.Rows+1;
        }
        else
        {
            if (before.Find(step.Id).Role != "段落")
                throw new InvalidOperationException(I18n.T("Core.TableEnd"));
            if (step.Kind == "text" && step.Value.IndexOfAny(['\r','\n','\a']) >= 0)
                throw new InvalidOperationException(I18n.T("Core.SingleParagraph"));
            Paragraph(step.Id,(range,_) =>
            {
                dynamic r = range;
                if (step.Kind == "text") r.Text = step.Value;
                else
                {
                    object font = r.Font;
                    try
                    {
                        if (step.Kind == "size") ((dynamic)font).Size=(float)step.X;
                        else if (step.Kind == "color") ((dynamic)font).Color=ColorTranslator.ToOle(ColorTranslator.FromHtml(step.Value));
                        else throw new InvalidOperationException(I18n.T("Core.WordUnsupported"));
                    }
                    finally { Release(font); }
                }
                return true;
            });
        }
        var after=Snapshot();
        bool match=step.Kind switch
        {
            "append" => WithContent(body => Normalize((string)((dynamic)body).Text)) == expected,
            "text" => after.Find(step.Id).Text == step.Value,
            "size" => after.Find(step.Id).Size == step.X,
            "color" => after.Find(step.Id).Color == step.Value.ToUpperInvariant(),
            _ => false
        };
        if (!match) { edits.Clear(); throw new InvalidOperationException(I18n.T("Core.WordVerify")); }
        if (before.Stamp != after.Stamp) edits.Push((before.Page,before.Stamp,page,after.Stamp));
        return after;
    }
}
