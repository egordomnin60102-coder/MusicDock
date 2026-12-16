using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using MusicDock.Core;

namespace MusicDock.Media
{
    /// <summary>
    /// Перехватывает медиаклавиши (в т.ч. кнопки гарнитуры, которые Windows превращает в медиаклавиши)
    /// и направляет их на выбранный источник вместо «того, кто успел».
    /// </summary>
    public sealed class MediaKeyHook : IDisposable
    {
        const int VK_NEXT = 0xB0, VK_PREV = 0xB1, VK_PLAYPAUSE = 0xB3;
        const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;

        readonly MediaHub _hub;
        readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        Native.HookProc _proc;
        IntPtr _hook;

        public MediaKeyHook(MediaHub hub) { _hub = hub; }

        public void Install()
        {
            _proc = Callback;
            using var p = Process.GetCurrentProcess();
            using var m = p.MainModule;
            _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(m.ModuleName), 0);
        }

        IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && Cfg.Current.InterceptMediaKeys)
                {
                    int vk = Marshal.ReadInt32(lParam);
                    int flags = Marshal.ReadInt32(lParam, 8);
                    bool injected = (flags & 0x10) != 0;
                    if (!injected && (vk == VK_NEXT || vk == VK_PREV || vk == VK_PLAYPAUSE))
                    {
                        var target = _hub.TargetForMediaKey();
                        if (target != null)
                        {
                            int msg = (int)wParam;
                            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                            {
                                Log.Fire(() => vk == VK_PLAYPAUSE ? target.TogglePlayPauseAsync()
                                              : vk == VK_NEXT ? target.NextAsync() : target.PreviousAsync());
                            }
                            return (IntPtr)1; // проглатываем, чтобы не сработал второй плеер
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write(ex); }
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        }
    }
}
