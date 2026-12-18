using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace BackgroundAutomation;

internal static class WindowFrameWorker
{
    public const string ApplicationName = "Window capture";
    const int MaxFramePixels = 16_777_216;
    internal readonly record struct Region(int X, int Y, int Width, int Height)
    {
        public bool Fits(int width, int height) =>
            X >= 0 && Y >= 0 && Width > 0 && Height > 0 &&
            (long)X + Width <= width && (long)Y + Height <= height;
    }
    internal readonly record struct Frame(int Width, int Height, string Hash)
    {
        public bool SameSize(Frame other) => Width == other.Width && Height == other.Height;
    }

    public static void Run()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Duet.Wire.Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), Duet.Wire.Utf8) { AutoFlush = true };
        while (input.ReadLine() is { } line)
        {
            object response;
            try
            {
                using var request = JsonDocument.Parse(line);
                var args = request.RootElement.GetProperty("args");
                var target = new BackgroundMouse.Target(new IntPtr(args.GetProperty("window").GetInt64()),
                    args.GetProperty("processId").GetUInt32());
                var region = args.GetProperty("region").Deserialize<Region>();
                response = Capture(target, region);
            }
            catch (Exception e) { response = new { error = e.Message }; }
            output.WriteLine(JsonSerializer.Serialize(response));
        }
    }

    static Frame Capture(BackgroundMouse.Target target, Region region)
    {
        BackgroundMouse.Validate(target, target.Window);
        if (Native.IsIconic(target.Window) || !Native.IsWindowVisible(target.Window) ||
            !Native.GetWindowRect(target.Window, out var bounds))
            throw new InvalidOperationException("Visual verification requires a visible, non-minimized target window.");
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        if (!region.Fits(width, height) || (long)width * height > MaxFramePixels)
            throw new ArgumentException("The verification region must fit inside a capturable window frame.");
        using var image = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(image))
        {
            // A transparent or unpainted frame must not be mistaken for a verified capture.
            graphics.Clear(Color.FromArgb(7, 53, 107));
            IntPtr dc = graphics.GetHdc();
            try
            {
                const uint renderFullContent = 2;
                if (!PrintWindow(target.Window, dc, renderFullContent))
                    throw new InvalidOperationException("The target did not render a background frame.");
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        BackgroundMouse.Validate(target, target.Window);
        if (Native.IsIconic(target.Window) || !Native.GetWindowRect(target.Window, out var after) ||
            after.Right - after.Left != width || after.Bottom - after.Top != height)
            throw new InvalidOperationException("The target window changed size while it was being captured.");
        return new Frame(width, height, HashRegion(image, region));
    }

    static string HashRegion(Bitmap image, Region region)
    {
        var data = image.LockBits(new Rectangle(region.X, region.Y, region.Width, region.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var row = new byte[region.Width * 4];
            bool painted = false;
            for (int y = 0; y < region.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                for (int x = 0; x < row.Length; x += 4)
                {
                    painted |= row[x] != 107 || row[x + 1] != 53 || row[x + 2] != 7;
                    row[x + 3] = 0;
                }
                hash.AppendData(row);
            }
            if (!painted) throw new InvalidOperationException("The target did not render the selected verification region.");
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { image.UnlockBits(data); }
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
}
