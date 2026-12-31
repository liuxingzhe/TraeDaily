using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

internal sealed class Client : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr wnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr wnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr wnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr wnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr wnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr wnd, int state);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr wnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr wnd, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr wnd, uint msg, IntPtr param, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder data, int size, out int needed);
    private delegate bool WindowVisitor(IntPtr handle, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor callback, IntPtr data);

    private readonly IntPtr handle;
    private readonly int pid;
    private readonly bool minimized;
    private readonly Size size;
    internal readonly float Scale;
    internal int Height => (int)Math.Round(size.Height / Scale);
    internal int Width => (int)Math.Round(size.Width / Scale);

    internal static bool DesktopAvailable()
    {
        var desktop = OpenInputDesktop(0, false, 1);
        if (desktop == IntPtr.Zero) return false;
        try {
            var name = new StringBuilder(64);
            return GetUserObjectInformation(desktop, 2, name, 128, out _) &&
                name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }

    private static IEnumerable<string> RunningPaths()
    {
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName("Trae CN"))
        using (process) {
            string file = null;
            try { if (process.SessionId == session) file = process.MainModule.FileName; }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
            if (file != null && Path.GetFileName(file).Equals("Trae CN.exe", StringComparison.OrdinalIgnoreCase))
                yield return file;
        }
    }

    // TRAE's installer registers custom directories (including non-system drives).
    internal static IEnumerable<string> InstalledPaths()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine }) {
            using var apps = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (apps == null) continue;
            foreach (string id in apps.GetSubKeyNames()) {
                using var app = apps.OpenSubKey(id);
                string name = app?.GetValue("DisplayName") as string;
                if (!string.Equals(name,"TRAE CN",StringComparison.OrdinalIgnoreCase) &&
                    name?.StartsWith("TRAE CN (",StringComparison.OrdinalIgnoreCase) != true) continue;
                string folder = (app.GetValue("InstallLocation") as string)?.Trim('"');
                if (!string.IsNullOrWhiteSpace(folder) && Path.IsPathRooted(folder) && !folder.StartsWith(@"\\"))
                    yield return Path.Combine(folder, "Trae CN.exe");
            }
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Trae CN\Trae CN.exe");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Trae CN\Trae CN.exe");
    }

    internal static string FindInstallation() => RunningPaths().Concat(InstalledPaths()).FirstOrDefault(File.Exists);

    private static Dictionary<IntPtr,int> Windows(string path)
    {
        var windows = new Dictionary<IntPtr,int>();
        EnumWindows((wnd, _) => {
            if (!IsWindowVisible(wnd)) return true;
            var name = new StringBuilder(64);
            GetClassName(wnd, name, name.Capacity);
            if (name.ToString() != "Chrome_WidgetWin_1") return true;
            GetWindowThreadProcessId(wnd, out int id);
            try {
                using var p = Process.GetProcessById(id);
                if (p.ProcessName.Equals("Trae CN", StringComparison.OrdinalIgnoreCase) &&
                    p.MainModule.FileName.Equals(path, StringComparison.OrdinalIgnoreCase) &&
                    (IsIconic(wnd) || (GetClientRect(wnd, out Rect r) && r.Right >= 600 && r.Bottom >= 460)))
                    windows.Add(wnd, id);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is System.ComponentModel.Win32Exception) { }
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    internal static Client Open(bool launch, out bool started)
    {
        started = false;
        if (!DesktopAvailable()) throw new InvalidOperationException("等待 Windows 桌面解锁。");
        string path = FindInstallation() ?? throw new FileNotFoundException("请先打开 TRAE 国内版并登录。");
        var windows = Windows(path);
        if (windows.Count == 0 && launch) {
            started = true;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) })?.Dispose();
            for (int i = 0; i < 50 && windows.Count == 0; i++) {
                Thread.Sleep(600);
                windows = Windows(path);
            }
        }
        if (windows.Count == 0) throw new InvalidOperationException("未找到 TRAE 国内版主窗口。");
        if (windows.Count > 1) throw new InvalidOperationException("存在多个 TRAE 窗口，请保留一个主窗口后重试。");
        var pair = windows.Single();
        return new Client(pair.Key, pair.Value);
    }

    private Client(IntPtr wnd, int id)
    {
        handle = wnd;
        pid = id;
        minimized = IsIconic(wnd);
        if (minimized) {
            ShowWindowAsync(wnd, 4); // SW_SHOWNOACTIVATE
            Thread.Sleep(900);
        }
        Scale = Math.Max(1, GetDpiForWindow(wnd) / 96f);
        size = GetSize();
    }

    private Size GetSize() => GetClientRect(handle, out var r) ? new Size(r.Right, r.Bottom) : Size.Empty;
    private void Validate()
    {
        GetWindowThreadProcessId(handle, out int owner);
        if (owner != pid || !DesktopAvailable() || !IsWindowVisible(handle) || IsIconic(handle) ||
            GetSize() != size || Width < 600 || Height < 460 || GetDpiForWindow(handle) != (int)(Scale * 96))
            throw new InvalidOperationException("TRAE 窗口已变化或桌面不可用，已停止。");
    }

    // Capture only this client's surface. Never store screenshots on disk.
    internal Bitmap Capture()
    {
        Validate();
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        try {
            using var g = Graphics.FromImage(bmp);
            var dc = g.GetHdc();
            try {
                if (!PrintWindow(handle, dc, 3)) throw new InvalidOperationException("无法读取 TRAE 窗口。");
            } finally { g.ReleaseHdc(dc); }
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }

    internal void Click(Point at)
    {
        Validate();
        if (at.X <= 0 || at.X > 420 || at.Y <= 0 || at.Y >= Height)
            throw new InvalidOperationException("目标超出 TRAE 侧栏，已停止。");
        var xy = (IntPtr)((int)Math.Round(at.X * Scale) | ((int)Math.Round(at.Y * Scale) << 16));
        // Address the verified window directly, without moving the system pointer.
        if (!PostMessage(handle, 0x200, IntPtr.Zero, xy) ||
            !PostMessage(handle, 0x201, (IntPtr)1, xy) ||
            !PostMessage(handle, 0x202, IntPtr.Zero, xy))
            throw new InvalidOperationException("TRAE 未接受窗口操作，请检查两个程序的权限是否一致。");
    }

    public void Dispose()
    {
        GetWindowThreadProcessId(handle, out int owner);
        if (minimized && owner == pid && !IsIconic(handle)) ShowWindowAsync(handle, 7);
    }
}
