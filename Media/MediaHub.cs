using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Control;
using MusicDock.Core;

namespace MusicDock.Media
{
    /// <summary>Собирает все источники (системные сеансы + VLC), выбирает активный.</summary>
    public sealed class MediaHub : IDisposable
    {
        readonly object _gate = new object();
        readonly Dictionary<string, SmtcSource> _smtc = new Dictionary<string, SmtcSource>();
        readonly Dictionary<string, bool> _wasPlaying = new Dictionary<string, bool>();
        readonly VlcSource _vlc = new VlcSource();
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        GlobalSystemMediaTransportControlsSessionManager _mgr;
        volatile bool _vlcAlive;
        readonly Dictionary<string, ProcessSource> _proc = new Dictionary<string, ProcessSource>();   // только из ProcLoop
        volatile ProcessSource[] _procList = Array.Empty<ProcessSource>();
        string _selectedId, _systemCurrentId;
        int _scheduled;
        readonly DateTime _startedAt = DateTime.UtcNow;

        public IReadOnlyList<MediaSource> Sources { get; private set; } = Array.Empty<MediaSource>();
        public MediaSource Active { get; private set; }
        public event Action Changed;

        public async Task StartAsync()
        {
            try
            {
                _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _mgr.SessionsChanged += (_, _) => SyncSessions();
                _mgr.CurrentSessionChanged += (_, _) => SyncSessions();
                SyncSessions();
            }
            catch (Exception ex) { Log.Write(ex); }

            _vlc.Updated += Schedule;
            _ = Task.Run(VlcLoop);
            _ = Task.Run(ProcLoop);
            _ = Task.Run(RepeatLoop);
        }

        async Task RepeatLoop()
        {
            var ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    SmtcSource[] arr;
                    lock (_gate) arr = _smtc.Values.ToArray();
                    foreach (var s in arr) s.TickFast();
                }
                catch (Exception ex) { Log.Write(ex); }
                try { await Task.Delay(350, ct); } catch { break; }
            }
        }

        async Task ProcLoop()
        {
            var ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                try { PollProcesses(); } catch (Exception ex) { Log.Write(ex); }
                try { await Task.Delay(1500, ct); } catch { break; }
            }
        }

        void PollProcesses()
        {
            var cfg = Cfg.Current;
            var wanted = new List<PlayerItem>();
            if (cfg.AutoDetectPlayers) wanted.AddRange(KnownPlayers.All);
            if (cfg.ExtraPlayers != null) wanted.AddRange(cfg.ExtraPlayers.Where(p => !string.IsNullOrWhiteSpace(p.Process)));

            HashSet<string> running;
            var all = Process.GetProcesses();
            try { running = new HashSet<string>(all.Select(p => p.ProcessName), StringComparer.OrdinalIgnoreCase); }
            finally { foreach (var p in all) p.Dispose(); }

            List<string> smtcIds;
            lock (_gate) smtcIds = _smtc.Keys.Select(AppNames.Clean).ToList();

            bool changed = false;
            var keep = new HashSet<string>();
            foreach (var item in wanted)
            {
                string proc = item.Process.Trim();
                if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) proc = proc.Substring(0, proc.Length - 4);
                string key = proc.ToLowerInvariant();
                if (key.Length == 0 || key.Contains("vlc") || !running.Contains(proc)) continue;
                bool covered = smtcIds.Any(id => id.Length >= 3 && (id.Contains(key) || key.Contains(id)));
                if (covered) continue;
                keep.Add(key);
                if (!_proc.TryGetValue(key, out var src))
                {
                    src = new ProcessSource(proc, item.Name);
                    src.Updated += Schedule;
                    _proc[key] = src; changed = true;
                }
                if (src.Poll()) changed = true;
            }
            foreach (var k in _proc.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                _proc[k].Updated -= Schedule; _proc.Remove(k); changed = true;
            }
            if (changed) { _procList = _proc.Values.ToArray(); Schedule(); }
        }

        void SyncSessions()
        {
            try
            {
                var list = _mgr.GetSessions();
                lock (_gate)
                {
                    var ids = new HashSet<string>();
                    foreach (var s in list)
                    {
                        var id = s.SourceAppUserModelId;
                        ids.Add(id);
                        if (!_smtc.ContainsKey(id))
                        {
                            var src = new SmtcSource(s);
                            src.Updated += Schedule;
                            _smtc[id] = src;
                        }
                    }
                    foreach (var id in _smtc.Keys.Where(k => !ids.Contains(k)).ToList())
                    {
                        _smtc[id].Updated -= Schedule;
                        _smtc[id].Dispose();
                        _smtc.Remove(id);
                    }
                    try { _systemCurrentId = _mgr.GetCurrentSession()?.SourceAppUserModelId; } catch { _systemCurrentId = null; }
                }
            }
            catch (Exception ex) { Log.Write(ex); }
            Schedule();
        }

        async Task VlcLoop()
        {
            var ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                int delay = 3000;
                try
                {
                    if (Cfg.Current.VlcEnabled && IsVlcRunning())
                    {
                        bool ok = await _vlc.PollAsync();
                        if (ok != _vlcAlive) { _vlcAlive = ok; Schedule(); }
                        delay = ok && _vlc.Snapshot.IsPlaying ? 1000 : 2000;
                    }
                    else if (_vlcAlive)
                    {
                        _vlcAlive = false; _vlc.Reset(); Schedule();
                    }
                }
                catch (Exception ex) { Log.Write(ex); }
                try { await Task.Delay(delay, ct); } catch { break; }
            }
        }

        static bool IsVlcRunning()
        {
            var ps = Process.GetProcessesByName("vlc");
            bool r = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
            return r;
        }

        void Schedule()
        {
            if (Interlocked.Exchange(ref _scheduled, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                await Task.Delay(60);
                Interlocked.Exchange(ref _scheduled, 0);
                try { Rebuild(); } catch (Exception ex) { Log.Write(ex); }
            });
        }

        void Rebuild()
        {
            var cfg = Cfg.Current;
            lock (_gate)
            {
                var list = new List<MediaSource>();
                var smtc = _smtc.Values.Where(s => s.Snapshot.HasMedia).OrderBy(s => s.AppName).ToList();
                bool vlcInSmtc = smtc.Any(s => s.Id.IndexOf("vlc", StringComparison.OrdinalIgnoreCase) >= 0);
                list.AddRange(smtc);
                if (_vlcAlive && _vlc.Snapshot.HasMedia && !vlcInSmtc) list.Add(_vlc);
                list.AddRange(_procList.Where(p => p.Snapshot.HasMedia));

                // Автопереключение на источник, который только что начал играть
                var prevActive = Active;
                foreach (var s in list)
                {
                    bool playing = s.Snapshot.IsPlaying;
                    _wasPlaying.TryGetValue(s.Id, out bool was);
                    if (playing && !was && cfg.ExclusivePlayback && (DateTime.UtcNow - _startedAt).TotalSeconds > 4)
                    {
                        // запустили новый источник — остальные ставим на паузу
                        foreach (var other in list)
                        {
                            if (ReferenceEquals(other, s) || !other.Snapshot.IsPlaying) continue;
                            var o = other;
                            Log.Fire(() => o.PauseAsync());
                        }
                    }
                    if (cfg.AutoFollowPlaying && playing && !was && (prevActive == null || !prevActive.Snapshot.IsPlaying))
                        _selectedId = s.Id;
                    _wasPlaying[s.Id] = playing;
                }
                foreach (var k in _wasPlaying.Keys.Where(k => list.All(x => x.Id != k)).ToList()) _wasPlaying.Remove(k);

                if (_selectedId != null && list.All(x => x.Id != _selectedId)) _selectedId = null;

                MediaSource active = list.FirstOrDefault(x => x.Id == _selectedId);
                if (active == null)
                {
                    if (cfg.PreferredSource == "Vlc")
                        active = list.FirstOrDefault(IsVlc);
                    active ??= list.FirstOrDefault(x => x.Snapshot.IsPlaying)
                            ?? list.FirstOrDefault(x => x.Id == _systemCurrentId)
                            ?? list.FirstOrDefault();
                }
                Sources = list;
                Active = active;
            }
            Changed?.Invoke();
        }

        static bool IsVlc(MediaSource s) => s is VlcSource || s.Id.IndexOf("vlc", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Выбрать источник вручную (повторный клик по выбранному — вернуть авто-режим).</summary>
        public void Select(MediaSource s)
        {
            lock (_gate) { _selectedId = _selectedId == s.Id ? null : s.Id; }
            Rebuild();
        }

        public void PauseAll()
        {
            foreach (var s in Sources)
                if (s.Snapshot.IsPlaying) { var x = s; Log.Fire(() => x.PauseAsync()); }
        }

        public MediaSource TargetForMediaKey()
        {
            if (Cfg.Current.MediaKeysTarget == "Vlc")
            {
                var v = Sources.FirstOrDefault(IsVlc);
                if (v != null) return v;
            }
            return Active;
        }

        public void Dispose()
        {
            _cts.Cancel();
            lock (_gate) { foreach (var s in _smtc.Values) s.Dispose(); _smtc.Clear(); }
        }
    }
}
