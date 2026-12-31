using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal enum DesktopMode { Unavailable, Interactive, Locked }

internal static class Session
{
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder data, int size, out int needed);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int infoClass, out IntPtr data, out int bytes);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr data);

    // Prefix of WTSINFOEXW on x64. The level-1 union is aligned to eight bytes.
    [StructLayout(LayoutKind.Explicit)]
    private struct Info {
        [FieldOffset(0)] internal int Level;
        [FieldOffset(8)] internal int SessionId;
        [FieldOffset(12)] internal int State;
        [FieldOffset(16)] internal int Flags;
    }

    internal static readonly int Id = Process.GetCurrentProcess().SessionId;
    private static bool IsDefault(IntPtr desktop)
    {
        if (desktop == IntPtr.Zero) return false;
        var name = new StringBuilder(64);
        return GetUserObjectInformation(desktop, 2, name, 128, out _) &&
            name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
    }

    internal static DesktopMode Classify(int state, int flags, bool normalInput)
    {
        if (state != 0) return DesktopMode.Unavailable; // WTSActive only
        if (flags == 0) return DesktopMode.Locked;
        return flags == 1 && normalInput ? DesktopMode.Interactive : DesktopMode.Unavailable;
    }

    internal static DesktopMode Current()
    {
        // Stay on the signed-in user's regular desktop, including during Win+L.
        // Never switch desktops or send input to the foreground window.
        if (Id <= 0 || !IsDefault(GetThreadDesktop(GetCurrentThreadId())))
            return DesktopMode.Unavailable;
        bool normal = false;
        var desktop = OpenInputDesktop(0, false, 1);
        if (desktop != IntPtr.Zero) {
            try { normal = IsDefault(desktop); }
            finally { CloseDesktop(desktop); }
        }
        if (!WTSQuerySessionInformation(IntPtr.Zero, Id, 25, out var data, out var bytes))
            return normal ? DesktopMode.Interactive : DesktopMode.Unavailable;
        try {
            if (data == IntPtr.Zero || bytes < Marshal.SizeOf<Info>()) return DesktopMode.Unavailable;
            var info = Marshal.PtrToStructure<Info>(data);
            return info.Level == 1 && info.SessionId == Id
                ? Classify(info.State,info.Flags,normal) : DesktopMode.Unavailable;
        }
        finally { WTSFreeMemory(data); }
    }
}
