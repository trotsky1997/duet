using I18n = Duet.I18n;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace BackgroundAutomation;

internal sealed partial class PowerPointComWorker : OfficeComWorker
{
    bool existed;
    bool userWindow;
    bool ownTake;
    long windowHandle;

    protected override object Execute(string action, JsonElement args)
    {
        if (action == "open") return Open(args);
        if (action == "attach") return Attach();
        RequireItem();
        return action switch
        {
            "scene" => Snapshot(PositiveIndex(args, "slide")),
            "apply" => Edit(args),
            "show" => Show(PositiveIndex(args,"slide"),args.TryGetProperty("studio",out var st)&&st.GetBoolean()),
            "current" => CurrentSlide(PositiveIndex(args,"slide")),
            "go" => Go(PositiveIndex(args,"slide")),
            "blank" => Blank(),
            "read_slide" => ReadSlide(PositiveIndex(args, "slide")),
            "add_slide" => AddSlide(args),
            "set_shape_text" => SetShapeText(args),
            "save_copy" => PublishCopy(args, ".pptx", stage => ((dynamic)Item!).SaveCopyAs(stage, 24)),
            _ => throw new ArgumentException("Unknown PowerPoint action."),
        };
    }

    object Open(JsonElement args)
    {
        if (Application != null) throw new InvalidOperationException("A PowerPoint session is already open.");
        SourcePath = args.TryGetProperty("path", out _) ? LocalPath(RequiredText(args, "path"), ".pptx") : null;
        if (SourcePath != null) VerifyPackage(SourcePath, "ppt/presentation.xml",
            "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml");
        existed = ProcessExists("POWERPNT");
        Application = Activate("PowerPoint.Application");
        dynamic app = Application;
        object presentations = app.Presentations;
        try
        {
            dynamic collection = presentations;
            Item = SourcePath == null ? collection.Add(0) : collection.Open(SourcePath, -1, -1, 0);
            dynamic presentation = Item;
            object windows = presentation.Windows;
            try
            {
                int windowCount = ((dynamic)windows).Count;
                if (windowCount != 0)
                {
                    userWindow = true;
                    throw new InvalidOperationException(I18n.T("Core.AttachPowerPoint"));
                }
                return new { version = (string)app.Version, sourcePath = SourcePath, windowCount,
                    slideCount = WithSlides(slides => (int)((dynamic)slides).Count), applicationWasRunning = existed };
            }
            finally { Release(windows); }
        }
        finally { Release(presentations); }
    }

    object Blank() => WithSlides(slides =>
    {
        object slide = ((dynamic)slides).Add(1,1); // ppLayoutTitle, native title and subtitle placeholders
        try { return new { slide = 1 }; }
        finally { Release(slide); }
    });

    long Hwnd(object view)
    {
        int value;
        try { value = (int)((dynamic)view).HWND; }
        catch {
            try {value = (int)((dynamic)Application!).HWND;}
            catch when (!existed && (int)((dynamic)Application!).Presentations.Count==1 && (int)((dynamic)Item!).Windows.Count==1) {
                var all=System.Diagnostics.Process.GetProcessesByName("POWERPNT");
                try{
                    if(all.Length!=1)throw new InvalidOperationException(I18n.T("Core.PowerPointProcess"));
                    var valid=new List<IntPtr>();
                    foreach(var item in Duet.WindowInput.List()){
                        if(item.Pid!=(uint)all[0].Id)continue;
                        var cls=new System.Text.StringBuilder(128);
                        GetClassName(item.Handle,cls,cls.Capacity);
                        if(cls.ToString()=="PPTFrameClass")valid.Add(item.Handle);
                    }
                    if(valid.Count!=1)throw new InvalidOperationException(I18n.T("Core.EditorCount", valid.Count));
                    return valid[0].ToInt64();
                }finally{foreach(var proc in all)proc.Dispose();}
            }
        }
        var handle = (IntPtr)(long)(uint)value;
        var root = Native.GetAncestor(handle,2);
        if (root == IntPtr.Zero) throw new InvalidOperationException(I18n.T("Core.NoPowerPoint"));
        return root.ToInt64();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder text,int length);

    object Attach()
    {
        if (Application != null) throw new InvalidOperationException(I18n.T("Core.HasTarget"));
        if (!ProcessExists("POWERPNT")) throw new InvalidOperationException(I18n.T("Core.OpenPowerPoint"));
        existed = true;
        userWindow = true;
        Application = Activate("PowerPoint.Application");
        dynamic app = Application;
        object window = app.ActiveWindow ?? throw new InvalidOperationException(I18n.T("Core.NoEditor"));
        try
        {
            windowHandle = Hwnd(window);
            Item = ((dynamic)window).Presentation;
            if ((int)((dynamic)Item).ReadOnly != 0) throw new InvalidOperationException(I18n.T("Core.ReadOnly"));
            int startPage = SelectedPage(window,1);
            return new { handle = windowHandle, page = startPage, name = (string)((dynamic)Item).Name,
                slideCount = WithSlides(slides => (int)((dynamic)slides).Count) };
        }
        finally { Release(window); }
    }

    static int SelectedPage(object window,int fallback)
    {
        try
        {
            object view = ((dynamic)window).View;
            try
            {
                object slide = ((dynamic)view).Slide;
                try { return (int)((dynamic)slide).SlideIndex; }
                finally { Release(slide); }
            }
            finally { Release(view); }
        }
        catch (System.Runtime.InteropServices.COMException) { return fallback; }
    }

    object Show(int page,bool studio=false)
    {
        if (userWindow) return new { handle = windowHandle };
        if (!existed) ((dynamic)Application!).Visible=-1;
        object window = ((dynamic)Item!).NewWindow();
        userWindow = true;
        ownTake=studio;
        try
        {
            for(int i=0;i<20;i++){
                try{windowHandle=Hwnd(window);break;}
                catch when(i<19){System.Threading.Thread.Sleep(95);}
            }
            if(studio){
                ((dynamic)window).WindowState=1;
                LiveOffice.Place((int)windowHandle,true);
                try{((dynamic)window).View.ZoomToFit=-1;}catch(System.Runtime.InteropServices.COMException){}
            }
            if (page > 1)
            {
                object view = ((dynamic)window).View;
                try { ((dynamic)view).GotoSlide(page); }
                finally { Release(view); }
            }
            return new { handle = windowHandle };
        }
        finally { Release(window); }
    }

    int VisiblePage(int fallback)
    {
        if (!userWindow) return fallback;
        object windows = ((dynamic)Item!).Windows;
        try
        {
            int count = (int)((dynamic)windows).Count;
            for (int i=1;i<=count;i++)
            {
                object window = ((dynamic)windows).Item(i);
                try { if (Hwnd(window) == windowHandle) return SelectedPage(window,fallback); }
                finally { Release(window); }
            }
            throw new InvalidOperationException(I18n.T("Core.Disconnected"));
        }
        finally { Release(windows); }
    }

    object CurrentSlide(int fallback) => new { page = VisiblePage(fallback) };

    Duet.Scene Go(int page)
    {
        if (userWindow)
        {
            EnsureFree();
            object windows = ((dynamic)Item!).Windows;
            try
            {
                int count = (int)((dynamic)windows).Count;
                bool found = false;
                for (int i=1;i<=count;i++)
                {
                    object window = ((dynamic)windows).Item(i);
                    try
                    {
                        if (Hwnd(window) != windowHandle) continue;
                        object view = ((dynamic)window).View;
                        try { ((dynamic)view).GotoSlide(page); }
                        finally { Release(view); }
                        found = true;
                        break;
                    }
                    finally { Release(window); }
                }
                if (!found) throw new InvalidOperationException(I18n.T("Core.Reconnect"));
            }
            finally { Release(windows); }
        }
        return Snapshot(page);
    }

    void EnsureFree()
    {
        if (!DesktopSession.HasInteractiveDesktop() ||
            (userWindow && (windowHandle == 0 || Duet.WindowInput.Owned((IntPtr)windowHandle))))
            throw new InvalidOperationException(I18n.T("Core.PowerPointBusy"));
    }

    object ReadSlide(int index) => WithSlide(index, slide =>
    {
        object shapes = ((dynamic)slide).Shapes;
        try
        {
            dynamic collection = shapes;
            int count = collection.Count;
            var results = new List<object>();
            for (int i = 1; i <= count; i++)
            {
                object shape = collection.Item(i);
                try
                {
                    dynamic value = shape;
                    string? text = (int)value.HasTextFrame == -1
                        ? WithTextRange(shape, range => ((string)((dynamic)range).Text).ReplaceLineEndings("\n")) : null;
                    results.Add(new { index = i, name = (string)value.Name, text });
                }
                finally { Release(shape); }
            }
            return new { slide = index, shapes = results };
        }
        finally { Release(shapes); }
    });

    object AddSlide(JsonElement args)
    {
        string title = RequiredText(args, "title", 2000);
        string body = args.TryGetProperty("body", out _) ? RequiredText(args, "body") : "";
        object pageSetup = ((dynamic)Item!).PageSetup;
        float width, height;
        try
        {
            width = ((dynamic)pageSetup).SlideWidth;
            height = ((dynamic)pageSetup).SlideHeight;
        }
        finally { Release(pageSetup); }
        return WithSlides(slides =>
        {
            dynamic collection = slides;
            int index = (int)collection.Count + 1;
            object slide = collection.Add(index, 12); // ppLayoutBlank
            try
            {
                object shapes = ((dynamic)slide).Shapes;
                try
                {
                    float margin = width * .06f;
                    AddTextBox(shapes, title, margin, height * .08f, width - 2 * margin, height * .16f, 32);
                    if (body.Length != 0)
                        AddTextBox(shapes, body, margin, height * .29f, width - 2 * margin, height * .63f, 20);
                }
                finally { Release(shapes); }
                return new { slide = index, added = true };
            }
            catch { ((dynamic)slide).Delete(); throw; }
            finally { Release(slide); }
        });
    }

    object SetShapeText(JsonElement args)
    {
        int index = PositiveIndex(args, "slide"), shapeIndex = PositiveIndex(args, "shape");
        string text = RequiredText(args, "text");
        return WithSlide(index, slide =>
        {
            object shapes = ((dynamic)slide).Shapes;
            try
            {
                dynamic collection = shapes;
                if (shapeIndex > (int)collection.Count) throw new ArgumentException("Shape index is outside the slide.");
                object shape = collection.Item(shapeIndex);
                try
                {
                    if ((int)((dynamic)shape).HasTextFrame != -1) throw new ArgumentException("The selected shape has no text frame.");
                    return WithTextRange(shape, range =>
                    {
                        ((dynamic)range).Text = text.ReplaceLineEndings("\r");
                        return new { slide = index, shape = shapeIndex, updated = true };
                    });
                }
                finally { Release(shape); }
            }
            finally { Release(shapes); }
        });
    }

    static void AddTextBox(object shapes, string text, float x, float y, float width, float height, float size)
    {
        object shape = ((dynamic)shapes).AddTextbox(1, x, y, width, height);
        try
        {
            WithTextRange(shape, range =>
            {
                dynamic textRange = range;
                textRange.Text = text.ReplaceLineEndings("\r");
                object font = textRange.Font;
                try { ((dynamic)font).Size = size; }
                finally { Release(font); }
                return true;
            });
        }
        finally { Release(shape); }
    }

    static T WithTextRange<T>(object shape, Func<object, T> action)
    {
        object frame = ((dynamic)shape).TextFrame;
        try
        {
            object range = ((dynamic)frame).TextRange;
            try { return action(range); }
            finally { Release(range); }
        }
        finally { Release(frame); }
    }

    T WithSlides<T>(Func<object, T> action)
    {
        object slides = ((dynamic)Item!).Slides;
        try { return action(slides); }
        finally { Release(slides); }
    }

    T WithSlide<T>(int index, Func<object, T> action) => WithSlides(slides =>
    {
        dynamic collection = slides;
        if (index > (int)collection.Count) throw new ArgumentException("Slide index is outside the presentation.");
        object slide = collection.Item(index);
        try { return action(slide); }
        finally { Release(slide); }
    });

    protected override void CloseItem(object item)
    {
        if (userWindow && !ownTake) return;
        dynamic deck = item;
        deck.Saved = -1;
        deck.Close();
    }

    protected override void CloseApplication(object application)
    {
        if (existed || (userWindow && !ownTake)) return;
        object decks = ((dynamic)application).Presentations;
        try { if ((int)((dynamic)decks).Count == 0) ((dynamic)application).Quit(); }
        finally { Release(decks); }
    }
}
