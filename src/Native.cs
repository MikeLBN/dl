// dl.exe - Windows API calls: folder picker, Downloads folder, staying awake, clipboard, taskbar progress.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dl
{
    public static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("shell32.dll")] public static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, UIntPtr wParam, string lParam, int flags, int timeout, out UIntPtr result);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool FreeConsole();
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GenerateConsoleCtrlEvent(int ctrlEvent, int group);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

        /// <summary>Ctrl+C for a hidden console program, as if it was pressed in its window. False if it couldn't be sent.
        /// dl itself ignores Ctrl+C from here on: call AllowCtrlC once the program has ended (programs dl starts inherit it).</summary>
        public static bool SendCtrlC(int pid)
        {
            try
            {
                if (!AttachConsole(pid)) return false;
                try { return SetConsoleCtrlHandler(IntPtr.Zero, true) && GenerateConsoleCtrlEvent(0, 0); }
                finally { FreeConsole(); }
            }
            catch { return false; }
        }
        public static void AllowCtrlC() { try { SetConsoleCtrlHandler(IntPtr.Zero, false); } catch { } }

        public const int WM_CLIPBOARDUPDATE = 0x031D;

        /// <summary>Keeps Windows from going to sleep while downloads run (the screen may still turn off).</summary>
        public static void KeepAwake(bool on)
        {
            try { SetThreadExecutionState(on ? 0x80000001u /* ES_CONTINUOUS | ES_SYSTEM_REQUIRED */ : 0x80000000u /* ES_CONTINUOUS */); } catch { }
        }

        /// <summary>The user's Downloads folder (it can be moved to another drive in its Properties).</summary>
        public static string DownloadsFolder
        {
            get
            {
                try
                {
                    IntPtr p;
                    if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0)
                    {
                        string s = Marshal.PtrToStringUni(p);
                        Marshal.FreeCoTaskMem(p);
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
                catch { }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }
    }

    // ---------------------------------------------------------------- folder picker (modern IFileOpenDialog)
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    public static class FolderPicker
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        /// <summary>Returns the chosen folder or null. Remembers the last folder per key.</summary>
        public static string Pick(string title, string okLabel, string key)
        {
            string last = Settings.Get("last." + key, "");
            string picked = null;
            try
            {
                var d = (IFileDialog)new FileOpenDialogRCW();
                uint opts; d.GetOptions(out opts);
                d.SetOptions(opts | 0x20 | 0x40 | 0x800 | 0x8);   // PICKFOLDERS | FORCEFILESYSTEM | PATHMUSTEXIST | NOCHANGEDIR
                d.SetTitle(title);
                d.SetOkButtonLabel(okLabel);
                if (last.Length > 0)
                {
                    try
                    {
                        Guid g = typeof(IShellItem).GUID; IShellItem item;
                        SHCreateItemFromParsingName(last, IntPtr.Zero, ref g, out item);
                        d.SetFolder(item);
                    }
                    catch { }
                }
                if (d.Show(IntPtr.Zero) != 0) return null;
                IShellItem res; d.GetResult(out res);
                res.GetDisplayName(0x80058000, out picked);    // SIGDN_FILESYSPATH
            }
            catch
            {
                // modern dialog unavailable - classic folder browser
                using (var fb = new FolderBrowserDialog { Description = title, ShowNewFolderButton = true })
                {
                    if (Directory.Exists(last)) fb.SelectedPath = last;
                    if (fb.ShowDialog() != DialogResult.OK) return null;
                    picked = fb.SelectedPath;
                }
            }
            if (!string.IsNullOrEmpty(picked)) Settings.Set("last." + key, picked);
            return picked;
        }
    }

    // ---------------------------------------------------------------- taskbar progress
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eee84"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int flags);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class TaskbarListRCW { }

    public enum TaskbarState { None = 0, Indeterminate = 1, Normal = 2, Error = 4, Paused = 8 }

    public class TaskbarProgress
    {
        ITaskbarList3 tb;
        bool tried;
        /// <summary>Connects to the taskbar on first use, so opening the window doesn't wait for it.</summary>
        bool Ready()
        {
            if (!tried)
            {
                tried = true;
                try { tb = (ITaskbarList3)new TaskbarListRCW(); tb.HrInit(); } catch { tb = null; }
            }
            return tb != null;
        }
        public void State(IntPtr hwnd, TaskbarState s) { try { if (Ready()) tb.SetProgressState(hwnd, (int)s); } catch { } }
        public void Value(IntPtr hwnd, double pct)
        {
            try { if (Ready()) tb.SetProgressValue(hwnd, (ulong)Math.Max(0, Math.Min(1000, pct * 10)), 1000); } catch { }
        }
    }
}
