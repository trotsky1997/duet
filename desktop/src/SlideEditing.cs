using I18n = Duet.I18n;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using Duet;

namespace BackgroundAutomation;

// Extends Computer Use Background's hidden, read-only/untitled PowerPoint worker.
internal sealed partial class PowerPointComWorker
{
    readonly Stack<(int Page, string Stamp, Element Old, string Kind)> edits = new();

    static string Hex(int rgb) => rgb < 0 ? "" : $"#{rgb & 255:X2}{rgb >> 8 & 255:X2}{rgb >> 16 & 255:X2}";
    static double Round(float x) => Math.Round(x, 2);
    static string Role(object shape)
    {
        dynamic item = shape;
        if ((int)item.Type != 14) return "";
        object format = item.PlaceholderFormat;
        try
        {
            return (int)((dynamic)format).Type switch
            {
                1 or 3 or 5 => "标题", 4 => "副标题", 15 => "页脚", _ => ""
            };
        }
        finally { Release(format); }
    }
    static T WithFont<T>(object range, Func<object,T> action)
    {
        object font = ((dynamic)range).Font;
        try { return action(font); }
        finally { Release(font); }
    }

    static T WithShape<T>(object slide, int id, Func<object,T> action)
    {
        object shapes = ((dynamic)slide).Shapes;
        try
        {
            object item = ((dynamic)shapes).Item(id);
            try { return action(item); }
            finally { Release(item); }
        }
        finally { Release(shapes); }
    }

    Scene Snapshot(int page, bool render = true) => WithSlide(page, slide =>
    {
        object setup = ((dynamic)Item!).PageSetup;
        int width, height, count;
        try
        {
            width = (int)Math.Round((float)((dynamic)setup).SlideWidth);
            height = (int)Math.Round((float)((dynamic)setup).SlideHeight);
        }
        finally { Release(setup); }
        int pages = WithSlides(slides => (int)((dynamic)slides).Count);
        object shapes = ((dynamic)slide).Shapes;
        try { count = ((dynamic)shapes).Count; }
        finally { Release(shapes); }
        var elements = new List<Element>();
        for (int i = 1; i <= count; i++)
        {
            elements.Add(WithShape(slide, i, shape =>
            {
                dynamic s = shape;
                double size = 0;
                string color = "";
                string? text = null;
                if ((int)s.HasTextFrame == -1)
                {
                    text = WithTextRange(shape, range =>
                    {
                        string value = ((string)((dynamic)range).Text).ReplaceLineEndings("\n");
                        WithFont(range, font =>
                        {
                            size = Round((float)((dynamic)font).Size);
                            object paint = ((dynamic)font).Color;
                            try { color = Hex((int)((dynamic)paint).RGB); }
                            finally { Release(paint); }
                            return true;
                        });
                        return value;
                    });
                }
                return new Element(i,(string)s.Name,text,Round((float)s.Left),Round((float)s.Top),
                    Round((float)s.Width),Round((float)s.Height),size,color,(int)s.Id,Role(shape),(int)s.Visible != 0);
            }));
        }
        string png = "";
        if (render)
        {
            string image = Path.Combine(Path.GetTempPath(), $"duet-{Guid.NewGuid():N}.png");
            try
            {
                int px = Math.Min(1280, (int)Math.Round(1152.0 * width / Math.Max(width,height)));
                ((dynamic)slide).Export(image, "PNG", px, (int)Math.Round(px * (double)height / width));
                png = Convert.ToBase64String(File.ReadAllBytes(image));
            }
            finally { if (File.Exists(image)) File.Delete(image); }
        }
        int slideId = ((dynamic)slide).SlideID;
        return new Scene(width, height, elements.ToArray(), png, Wire.Fingerprint(new { width,height,page,pages,slideId,elements }),
            page,pages,windowHandle,SlideId:slideId);
    });

    Scene Edit(JsonElement args)
    {
        int page = PositiveIndex(args,"slide");
        var action = args.GetProperty("action").Deserialize<Act>(Wire.Json)!;
        if (page != VisiblePage(page)) throw new InvalidOperationException(I18n.T("Core.NewSlide"));
        var before = Snapshot(page,false);
        if (before.Stamp != RequiredText(args,"stamp"))
            throw new InvalidOperationException(I18n.T("Core.SlideChanged"));
        action.Check(before,"ppt");
        EnsureFree();
        if (action.Kind == "add")
        {
            string[] parts = action.Value.ReplaceLineEndings("\n").Split('\n',2);
            AddSlide(JsonSerializer.SerializeToElement(new { title = parts[0], body = parts.Length > 1 ? parts[1] : "" }));
            var created = Go(before.Pages + 1);
            if (created.Items.Length == 0 || created.Items[0].Text != parts[0] ||
                (parts.Length > 1 && parts[1].Length > 0 && created.Items.ElementAtOrDefault(1)?.Text != parts[1]))
                throw new InvalidOperationException(I18n.T("Core.Submitted"));
            edits.Push((created.Page,created.Stamp,created.Items[0],"add"));
            return created;
        }
        bool undo = action.Kind == "undo";
        Element prior, desired;
        string kind;
        if (undo)
        {
            if (!edits.TryPeek(out var last) || last.Page != page || last.Stamp != before.Stamp)
                throw new InvalidOperationException(I18n.T("Core.UndoSlide"));
            if (last.Kind == "add")
            {
                if (userWindow || before.Pages <= 1)
                    throw new InvalidOperationException(I18n.T("Core.UndoInPowerPoint"));
                WithSlide(page,slide => { ((dynamic)slide).Delete(); return true; });
                edits.Pop();
                return Snapshot(page-1);
            }
            desired = last.Old;
            prior = before.Find(desired.Id);
            kind = last.Kind;
        }
        else
        {
            prior = before.Find(action.Id);
            kind = action.Kind;
            desired = kind switch
            {
                "move" => prior with { X = action.X, Y = action.Y },
                "scale" => prior with { W = prior.W * action.X / 100, H = prior.H * action.X / 100 },
                "text" => prior with { Text = action.Value.ReplaceLineEndings("\n") },
                "size" when prior.Size > 0 => prior with { Size = action.X },
                "color" when prior.Color != "" => prior with { Color = action.Value.ToUpperInvariant() },
                _ => throw new InvalidOperationException(I18n.T("Core.MixedFormat"))
            };
        }

        WithSlide(page, slide => WithShape(slide, desired.Id, shape =>
        {
            dynamic obj = shape;
            if ((int)obj.Id != prior.ShapeId || (int)((dynamic)slide).SlideID != before.SlideId)
                throw new InvalidOperationException(I18n.T("Core.ObjectChanged"));
            if (kind == "move") { obj.Left = (float)desired.X; obj.Top = (float)desired.Y; }
            else if (kind == "scale")
            {
                obj.Width = (float)desired.W;
                if (Math.Abs((float)obj.Height - desired.H) > .1) obj.Height = (float)desired.H;
            }
            else WithTextRange(shape, range =>
            {
                if (kind == "text") ((dynamic)range).Text = desired.Text!.ReplaceLineEndings("\r");
                else WithFont(range, font =>
                {
                    if (kind == "size") ((dynamic)font).Size = (float)desired.Size;
                    else
                    {
                        object paint = ((dynamic)font).Color;
                        try { ((dynamic)paint).RGB = ColorTranslator.ToOle(ColorTranslator.FromHtml(desired.Color)); }
                        finally { Release(paint); }
                    }
                    return true;
                });
                return true;
            });
            return true;
        }));
        var after = Snapshot(page);
        var actual = after.Find(desired.Id);
        bool verified = kind switch
        {
            "move" => Math.Abs(actual.X - desired.X) < .2 && Math.Abs(actual.Y - desired.Y) < .2,
            "scale" => Math.Abs(actual.W - desired.W) < .2 && Math.Abs(actual.H - desired.H) < .2,
            "text" => actual.Text == desired.Text, "size" => Math.Abs(actual.Size - desired.Size) < .1,
            "color" => actual.Color == desired.Color, _ => false
        };
        if (!verified || actual.ShapeId != prior.ShapeId || after.SlideId != before.SlideId)
            throw new InvalidOperationException(I18n.T("Core.PowerPointCheck"));
        if (undo) edits.Pop();
        else edits.Push((page, after.Stamp, prior, kind));
        return after;
    }
}
