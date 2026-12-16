using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MusicDock.Core
{
    /// <summary>
    /// Пока плашка открыта, следит за мышью и сменой активного окна во всей системе.
    /// Любой клик мимо плашки/виджета, Alt+Tab, Win, смена рабочего стола → вызывается onOutside.
    /// </summary>
    internal sealed class OutsideWatcher : IDisposable
    {
        readonly Func<IntPtr[]> _inside;
        readonly Action _outside;
        readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        Native.HookProc _mouseProc;
        Native.WinEventProc _evtProc;
        IntPtr _mouseHook;
        readonly List<IntPtr> _evtHooks = new List<IntPtr>();
        DateTime _startedAt;

        public OutsideWatcher(Func<IntPtr[]> insideWindows, Action onOutside)
        {
            _inside = insideWindows; _outside = onOutside;
        }

        public bool Running => _mouseHook != IntPtr.Zero;

        public void Start()
        {
            if (Running) return;
            _startedAt = DateTime.UtcNow;
            try
            {
                _mouseProc = MouseCb;
                using var p = Process.GetCurrentProcess();
                using var m = p.MainModule;
                _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, Native.GetModuleHandle(m.ModuleName), 0);

                _evtProc = EventCb;
                foreach (var ev in new[] { Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_SWITCHSTART, Native.EVENT_SYSTEM_DESKTOPSWITCH })
                {
                    var h = Native.SetWinEventHook(ev, ev, IntPtr.Zero, _evtProc, 0, 0, 0);
                    if (h != IntPtr.Zero) _evtHooks.Add(h);
                }
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        public void Stop()
        {
            if (_mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
            foreach (var h in _evtHooks) Native.UnhookWinEvent(h);
            _evtHooks.Clear();
        }

        bool IsInside(int x, int y)
        {
            foreach (var h in _inside())
            {
                if (h == IntPtr.Zero || !Native.IsWindowVisible(h)) continue;
                if (Native.GetWindowRect(h, out var r) && x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom) return true;
            }
            return false;
        }

        IntPtr MouseCb(int n, IntPtr w, IntPtr l)
        {
            try
            {
                if (n >= 0)
                {
                    int m = (int)w;
                    // нажатия кнопок мыши: левая, правая, средняя, боковые
                    if (m == 0x201 || m == 0x204 || m == 0x207 || m == 0x20B)
                    {
                        int x = Marshal.ReadInt32(l, 0), y = Marshal.ReadInt32(l, 4);
                        if (!IsInside(x, y)) _ui.BeginInvoke(new Action(() => _outside()));
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(_mouseHook, n, w, l);
        }

        void EventCb(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            try
            {
                if (evt == Native.EVENT_SYSTEM_FOREGROUND)
                {
                    if ((DateTime.UtcNow - _startedAt).TotalMilliseconds < 400) return;   // фокус только что отдали самой плашке
                    if (hwnd == IntPtr.Zero) return;
                    var root = Native.GetAncestor(hwnd, Native.GA_ROOT);
                    if (root == IntPtr.Zero) root = hwnd;
                    foreach (var h in _inside()) if (h != IntPtr.Zero && (h == root || h == hwnd)) return;
                }
                _ui.BeginInvoke(new Action(() => _outside()));
            }
            catch { }
        }

        public void Dispose() => Stop();
    }
}
