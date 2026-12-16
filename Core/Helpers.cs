using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MusicDock.Core
{
    public static class StartupService
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "MusicDock";

        public static bool IsEnabled()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue(ValueName) != null;
            }
            catch { return false; }
        }

        public static void Set(bool enable)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enable) k.SetValue(ValueName, "\"" + Environment.ProcessPath + "\"");
                else k.DeleteValue(ValueName, false);
            }
            catch (Exception ex) { Log.Write(ex); }
        }
    }

    public static class ThemeHelper
    {
        /// <summary>true — панель задач светлая (нужен тёмный текст).</summary>
        public static bool TaskbarIsLight()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }
    }

    public static class ImageUtil
    {
        public static ImageSource FromBytes(byte[] bytes, int decodeWidth)
        {
            try
            {
                using var ms = new MemoryStream(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = decodeWidth;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }
    }
}

namespace MusicDock.Core
{
    public static class Launcher
    {
        public static string FindVlc()
        {
            try
            {
                foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                             Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                {
                    var p = Path.Combine(root, "VideoLAN", "VLC", "vlc.exe");
                    if (File.Exists(p)) return p;
                }
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\VideoLAN\VLC");
                if (k?.GetValue("InstallDir") is string dir)
                {
                    var p = Path.Combine(dir, "vlc.exe");
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return null;
        }

        public static void Open(string target)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(target)) return;
                if (target.Trim().Equals("vlc", StringComparison.OrdinalIgnoreCase))
                {
                    var v = FindVlc();
                    if (v != null) Process.Start(new ProcessStartInfo(v) { UseShellExecute = true });
                    return;
                }
                Process.Start(new ProcessStartInfo(target.Trim()) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        public static void PlayFile(string path)
        {
            try
            {
                var v = FindVlc();
                if (v != null) Process.Start(new ProcessStartInfo(v, "\"" + path + "\"") { UseShellExecute = false });
                else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Write(ex); }
        }
    }

    public static class Backdrop
    {
        /// <summary>Акрил / Мика / без эффекта. Win11 — системный backdrop, Win10 — акрил через composition API.</summary>
        public static void Apply(Window w, bool dark, string kind)
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            var src = HwndSource.FromHwnd(h);
            bool win11 = Native.IsWin11;
            var flyBg = Themes.Get(Cfg.Current.Theme).FlyoutBg;

            int d = dark ? 1 : 0;
            if (Native.DwmSetWindowAttribute(h, 20, ref d, 4) != 0) Native.DwmSetWindowAttribute(h, 19, ref d, 4);

            if (win11)
            {
                if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
                int round = 2, type = kind == "Mica" ? 2 : kind == "None" ? 1 : 3;
                Native.DwmSetWindowAttribute(h, 33, ref round, 4);
                Native.DwmSetWindowAttribute(h, 38, ref type, 4);
                var m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(h, ref m);
                return;
            }

            // Windows 10
            if (kind == "None")
            {
                if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Color.FromRgb(flyBg.R, flyBg.G, flyBg.B);
                SetAccent(h, 0, 0);
                var m0 = new Native.MARGINS();
                Native.DwmExtendFrameIntoClientArea(h, ref m0);
                return;
            }
            if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
            var m1 = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(h, ref m1);
            // Мика в Win10 нет — используем обычное размытие; «Акрил» — настоящий акрил (1803+)
            int tint = unchecked((int)((0x30u << 24) | ((uint)flyBg.B << 16) | ((uint)flyBg.G << 8) | flyBg.R));
            SetAccent(h, kind == "Mica" ? 3 : 4, tint);
        }

        static void SetAccent(IntPtr h, int state, int color)
        {
            var ptr = IntPtr.Zero;
            try
            {
                var policy = new Native.AccentPolicy { AccentState = state, AccentFlags = 0, GradientColor = color };
                int size = System.Runtime.InteropServices.Marshal.SizeOf(policy);
                ptr = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
                System.Runtime.InteropServices.Marshal.StructureToPtr(policy, ptr, false);
                var data = new Native.WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
                Native.SetWindowCompositionAttribute(h, ref data);
            }
            catch { }
            finally { if (ptr != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(ptr); }
        }
    }

    /// <summary>Классические плееры без системного управления мультимедиа: определяются по окну и звуку.</summary>
    public static class KnownPlayers
    {
        public static readonly PlayerItem[] All =
        {
            new PlayerItem { Name = "foobar2000", Process = "foobar2000" },
            new PlayerItem { Name = "AIMP", Process = "AIMP" },
            new PlayerItem { Name = "PotPlayer", Process = "PotPlayerMini64" },
            new PlayerItem { Name = "PotPlayer", Process = "PotPlayerMini" },
            new PlayerItem { Name = "PotPlayer", Process = "PotPlayer64" },
            new PlayerItem { Name = "MPC-HC", Process = "mpc-hc64" },
            new PlayerItem { Name = "MPC-HC", Process = "mpc-hc" },
            new PlayerItem { Name = "MPC-BE", Process = "mpc-be64" },
            new PlayerItem { Name = "MPC-BE", Process = "mpc-be" },
            new PlayerItem { Name = "Windows Media Player", Process = "wmplayer" },
            new PlayerItem { Name = "Winamp", Process = "winamp" },
            new PlayerItem { Name = "MusicBee", Process = "MusicBee" },
            new PlayerItem { Name = "iTunes", Process = "iTunes" },
            new PlayerItem { Name = "KMPlayer", Process = "KMPlayer64" },
            new PlayerItem { Name = "GOM Player", Process = "GOM" },
            new PlayerItem { Name = "mpv", Process = "mpv" },
        };
    }

    /// <summary>Ищет установленные плееры (App Paths в реестре + типовые папки).</summary>
    public static class PlayerDiscovery
    {
        static readonly (string name, string exe, string[] guess)[] Candidates =
        {
            ("foobar2000", "foobar2000.exe", new[] { @"foobar2000\foobar2000.exe" }),
            ("AIMP", "AIMP.exe", new[] { @"AIMP\AIMP.exe" }),
            ("PotPlayer", "PotPlayerMini64.exe", new[] { @"DAUM\PotPlayer\PotPlayerMini64.exe", @"PotPlayer\PotPlayerMini64.exe" }),
            ("MPC-HC", "mpc-hc64.exe", new[] { @"MPC-HC\mpc-hc64.exe" }),
            ("MPC-BE", "mpc-be64.exe", new[] { @"MPC-BE x64\mpc-be64.exe", @"MPC-BE\mpc-be.exe" }),
            ("Windows Media Player", "wmplayer.exe", new[] { @"Windows Media Player\wmplayer.exe" }),
            ("Winamp", "winamp.exe", new[] { @"Winamp\winamp.exe" }),
            ("MusicBee", "MusicBee.exe", new[] { @"MusicBee\MusicBee.exe" }),
            ("iTunes", "iTunes.exe", new[] { @"iTunes\iTunes.exe" }),
        };

        public static System.Collections.Generic.List<LaunchItem> Scan()
        {
            var res = new System.Collections.Generic.List<LaunchItem>();
            var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            foreach (var (name, exe, guess) in Candidates)
            {
                string path = null;
                try
                {
                    foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                    {
                        using var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                        if (k?.GetValue(null) is string v)
                        {
                            v = v.Trim('"');
                            if (File.Exists(v)) { path = v; break; }
                        }
                    }
                }
                catch { }
                if (path == null)
                    foreach (var root in roots)
                        foreach (var g in guess)
                        {
                            var p = Path.Combine(root, g);
                            if (File.Exists(p)) { path = p; break; }
                        }
                if (path != null) res.Add(new LaunchItem { Name = name, Target = path });
            }
            return res;
        }
    }
}
