using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace BackgroundAutomation;

internal static class ShellFileCopy
{
    static readonly Guid ShellItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    const uint Silent = 0x0004, NoConfirmation = 0x0010, NoConfirmMakeDirectory = 0x0200,
        NoErrorUi = 0x0400, NoConnectedElements = 0x2000, EarlyFailure = 0x00100000;

    public static void Copy(string source, string destination, string parent)
    {
        string stage = Path.Combine(parent, ".computer-use-copy-" + Guid.NewGuid().ToString("N"));
        if (!CreateDirectory(stage, IntPtr.Zero)) throw new Win32Exception();
        string fileName = Path.GetFileName(source);
        string stagedFile = Path.Combine(stage, fileName);
        try
        {
            CopyIntoStage(source, stage);
            if (!File.Exists(stagedFile)) throw new IOException("Windows Shell did not produce the staged copy.");
            File.Move(stagedFile, destination, overwrite: false);
        }
        finally
        {
            // This directory was created for one file. Never recurse into its contents.
            try
            {
                if (File.Exists(stagedFile))
                {
                    File.SetAttributes(stagedFile, FileAttributes.Normal);
                    File.Delete(stagedFile);
                }
                Directory.Delete(stage);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static void CopyIntoStage(string source, string stage)
    {
        var operation = (IFileOperation)new FileOperation();
        IntPtr item = IntPtr.Zero, folder = IntPtr.Zero;
        try
        {
            operation.SetOperationFlags(Silent | NoConfirmation | NoConfirmMakeDirectory |
                NoErrorUi | NoConnectedElements | EarlyFailure);
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(source, IntPtr.Zero, ShellItemId, out item));
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(stage, IntPtr.Zero, ShellItemId, out folder));
            operation.CopyItem(item, folder, null, IntPtr.Zero);
            int result = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            Marshal.ThrowExceptionForHR(result);
            if (aborted) throw new IOException("Windows Shell did not complete the copy.");
        }
        finally
        {
            Marshal.ReleaseComObject(operation);
            if (item != IntPtr.Zero) Marshal.Release(item);
            if (folder != IntPtr.Zero) Marshal.Release(folder);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateDirectory(string path, IntPtr security);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, in Guid iid, out IntPtr item);

    [ComImport, Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]
    class FileOperation { }

    // Slots follow IFileOperation in the Windows SDK. The unused slots preserve vtable order.
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr window);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr sink);
        void MoveItems(IntPtr items, IntPtr destination);
        void CopyItem(IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr sink);
        void CopyItems(IntPtr items, IntPtr destination);
        void DeleteItem(IntPtr item, IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string? template, IntPtr sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
