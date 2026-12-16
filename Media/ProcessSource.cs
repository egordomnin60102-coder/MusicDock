using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MusicDock.Core;

namespace MusicDock.Media
{
    /// <summary>
    /// Классический плеер без системного управления мультимедиа (foobar2000, AIMP, PotPlayer, MPC, Winamp, WMP…).
    /// Название берётся из заголовка окна, «играет» — по активному звуку процесса, управление — командами WM_APPCOMMAND.
    /// </summary>
    public sealed class ProcessSource : MediaSource
    {
        const int CMD_NEXT = 11, CMD_PREV = 12, CMD_PLAYPAUSE = 14;

        readonly string _proc, _name;
        readonly Regex _suffix;
        IntPtr _hwnd;

        public ProcessSource(string process, string name)
        {
            _proc = process; _name = string.IsNullOrWhiteSpace(name) ? process : name;
            _suffix = new Regex(@"\s*[-–—|\[(]\s*(?:" + Regex.Escape(_name) + "|" + Regex.Escape(_proc) + @")[^\]\)]*[\]\)]?\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public override string Id => "proc:" + _proc.ToLowerInvariant();
        public override string AppName => _name;
        public override string ProcessKey => _proc.ToLowerInvariant();

        /// <summary>Обновляет состояние. true — что-то изменилось.</summary>
        public bool Poll()
        {
            string raw = FindTitle(out _hwnd);
            string t = (raw ?? "").Trim();
            t = _suffix.Replace(t, "").Trim();
            if (t.Equals(_name, StringComparison.OrdinalIgnoreCase) || t.Equals(_proc, StringComparison.OrdinalIgnoreCase)) t = "";

            string title = t, artist = "";
            int i = t.IndexOf(" - ", StringComparison.Ordinal);
            if (i > 0 && t.IndexOf(" - ", i + 3, StringComparison.Ordinal) < 0)
            {
                artist = t.Substring(0, i).Trim();
                title = t.Substring(i + 3).Trim();
            }

            bool playing = t.Length > 0 && VolumeService.IsProcessPlaying(_proc);
            var prev = Snapshot;
            if (prev.Title == title && prev.Artist == artist && prev.IsPlaying == playing && prev.HasMedia == (title.Length > 0)) return false;

            Snapshot = new MediaSnapshot
            {
                Title = title, Artist = artist, IsPlaying = playing,
                CanSeek = false, CanNext = true, CanPrev = true, CanShuffle = false, CanRepeat = false,
            };
            RaiseUpdated();
            return true;
        }

        string FindTitle(out IntPtr hwnd)
        {
            hwnd = IntPtr.Zero;
            var pids = new HashSet<uint>();
            foreach (var p in Process.GetProcessesByName(_proc)) { try { pids.Add((uint)p.Id); } finally { p.Dispose(); } }
            if (pids.Count == 0) return null;

            string best = null; IntPtr bestH = IntPtr.Zero;
            Native.EnumWindows((h, _) =>
            {
                if (!Native.IsWindowVisible(h)) return true;
                Native.GetWindowThreadProcessId(h, out uint pid);
                if (!pids.Contains(pid)) return true;
                var sb = new StringBuilder(512);
                if (Native.GetWindowText(h, sb, sb.Capacity) <= 0) return true;
                var txt = sb.ToString();
                if (txt.Length == 0) return true;
                if (best == null || txt.Length > best.Length) { best = txt; bestH = h; }
                return true;
            }, IntPtr.Zero);
            hwnd = bestH;
            return best;
        }

        public override Task TogglePlayPauseAsync() { Native.SendAppCommand(_hwnd, CMD_PLAYPAUSE); return Task.CompletedTask; }
        public override Task NextAsync() { Native.SendAppCommand(_hwnd, CMD_NEXT); return Task.CompletedTask; }
        public override Task PreviousAsync() { Native.SendAppCommand(_hwnd, CMD_PREV); return Task.CompletedTask; }
        public override Task PauseAsync() { if (Snapshot.IsPlaying) Native.SendAppCommand(_hwnd, CMD_PLAYPAUSE); return Task.CompletedTask; }
        public override Task SeekAsync(TimeSpan position) => Task.CompletedTask;

        public override Task SetVolumeAsync(double v)
        {
            VolumeService.SetVolumeFor(this, v);
            return Task.CompletedTask;
        }
    }
}
