using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MusicDock.Core
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_TOP = IntPtr.Zero;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        public const int WS_POPUP = unchecked((int)0x80000000), WS_CHILD = 0x40000000, WS_CLIPSIBLINGS = 0x04000000;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
        public const uint EVENT_SYSTEM_FOREGROUND = 0x3, EVENT_SYSTEM_SWITCHSTART = 0x14, EVENT_SYSTEM_DESKTOPSWITCH = 0x20;
        public const uint GA_PARENT = 1, GA_ROOT = 2;
        public const uint WM_APPCOMMAND = 0x0319;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string wnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string wnd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
        [DllImport("user32.dll")] public static extern int SetWindowCompositionAttribute(IntPtr h, ref WindowCompositionAttributeData data);

        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);

        public static bool IsWin11 => Environment.OSVersion.Version.Build >= 22000;

        /// <summary>Надёжно выводит окно на передний план (обходит запрет Windows на кражу фокуса).</summary>
        public static void ForceForeground(IntPtr h)
        {
            try
            {
                var fg = GetForegroundWindow();
                uint cur = GetCurrentThreadId();
                uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
                if (fgThread != 0 && fgThread != cur)
                {
                    AttachThreadInput(cur, fgThread, true);
                    SetForegroundWindow(h);
                    AttachThreadInput(cur, fgThread, false);
                }
                else SetForegroundWindow(h);
            }
            catch { }
        }

        /// <summary>true, если окно 'above' лежит выше окна 'me' в Z-порядке.</summary>
        public static bool IsAbove(IntPtr above, IntPtr me)
        {
            if (above == IntPtr.Zero) return false;
            var h = GetWindow(me, 3); // GW_HWNDPREV
            int guard = 0;
            while (h != IntPtr.Zero && guard++ < 3000)
            {
                if (h == above) return true;
                h = GetWindow(h, 3);
            }
            return false;
        }

        public static IntPtr TaskbarHwnd => FindWindow("Shell_TrayWnd", null);

        /// <summary>Находит панель задач и область трея (в физических пикселях).</summary>
        public static bool TryGetTaskbar(out RECT taskbar, out RECT tray, out bool trayOk)
        {
            taskbar = default; tray = default; trayOk = false;
            var h = FindWindow("Shell_TrayWnd", null);
            if (h == IntPtr.Zero || !GetWindowRect(h, out taskbar)) return false;
            var t = FindWindowEx(h, IntPtr.Zero, "TrayNotifyWnd", null);
            if (t != IntPtr.Zero && GetWindowRect(t, out tray))
                trayOk = tray.Width > 20 && tray.Left > taskbar.Left + taskbar.Width / 2 && tray.Left < taskbar.Right;
            return true;
        }

        public static bool IsFullscreenBusy()
        {
            try
            {
                return SHQueryUserNotificationState(out int s) == 0 && (s == 2 || s == 3 || s == 4);
            }
            catch { return false; }
        }

        /// <summary>Команда «как с мультимедийной клавиши» прямо в окно плеера (WM_APPCOMMAND).</summary>
        public static void SendAppCommand(IntPtr hwnd, int cmd)
        {
            if (hwnd == IntPtr.Zero) return;
            PostMessage(hwnd, WM_APPCOMMAND, hwnd, (IntPtr)((long)cmd << 16));
        }
    }
}
