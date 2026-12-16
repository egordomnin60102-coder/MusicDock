using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using MusicDock.Core;

namespace MusicDock.Media
{
    public sealed class MixerEntry
    {
        public string Key = "";      // имя процесса
        public string Name = "";
        public double Volume;
        public bool Muted, Active;
    }

    /// <summary>Громкость приложений (микшер Windows) и общая громкость.</summary>
    public static class VolumeService
    {
        static readonly Dictionary<string, string> Alias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["yandex"] = "browser", ["telegramdesktop"] = "telegram",
        };

        static string ProcessKey(string appId)
        {
            var c = AppNames.Clean(appId);
            return Alias.TryGetValue(c, out var a) ? a : c;
        }

        static string KeyFor(MediaSource s) => s.ProcessKey ?? ProcessKey(s.Id);

        public static bool IsProcessPlaying(string proc)
        {
            try
            {
                var dev = Device(out var en);
                using (en) using (dev)
                {
                    var key = proc.ToLowerInvariant();
                    foreach (var x in AllSessions(dev))
                        if (Matches(x.proc, key) && x.sc.State == AudioSessionState.AudioSessionStateActive) return true;
                }
            }
            catch { }
            return false;
        }

        static bool Matches(string proc, string key)
        {
            proc = proc.ToLowerInvariant();
            if (proc == key) return true;
            if (key.Length >= 3 && proc.Contains(key)) return true;
            if (proc.Length >= 3 && key.Contains(proc)) return true;
            return false;
        }

        /// <summary>Все аудио-сеансы с именем процесса.</summary>
        static List<(AudioSessionControl sc, string proc)> AllSessions(MMDevice dev)
        {
            var result = new List<(AudioSessionControl, string)>();
            var mgr = dev.AudioSessionManager;
            mgr.RefreshSessions();
            var sessions = mgr.Sessions;
            var names = new Dictionary<uint, string>();
            for (int i = 0; i < sessions.Count; i++)
            {
                var sc = sessions[i];
                uint pid;
                try { pid = sc.GetProcessID; } catch { continue; }
                if (pid == 0) continue;
                if (!names.TryGetValue(pid, out var name))
                {
                    try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
                    catch { name = ""; }
                    names[pid] = name;
                }
                if (name.Length > 0) result.Add((sc, name));
            }
            return result;
        }

        static MMDevice Device(out MMDeviceEnumerator en)
        {
            en = new MMDeviceEnumerator();
            return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }

        // ---------- громкость источника ----------

        public static double GetVolumeFor(MediaSource s)
        {
            if (s is VlcSource) return s.Snapshot.Volume ?? 1.0;
            try
            {
                var dev = Device(out var en);
                using (en) using (dev)
                {
                    var key = KeyFor(s);
                    var list = AllSessions(dev).Where(x => Matches(x.proc, key)).ToList();
                    if (list.Count > 0) return list.Max(x => x.sc.SimpleAudioVolume.Volume);
                    return dev.AudioEndpointVolume.MasterVolumeLevelScalar;
                }
            }
            catch (Exception ex) { Log.Write(ex); return 1.0; }
        }

        public static void SetVolumeFor(MediaSource s, double v)
        {
            v = Math.Clamp(v, 0, 1);
            try
            {
                var dev = Device(out var en);
                using (en) using (dev)
                {
                    var key = KeyFor(s);
                    var list = AllSessions(dev).Where(x => Matches(x.proc, key)).ToList();
                    if (list.Count > 0) { foreach (var x in list) x.sc.SimpleAudioVolume.Volume = (float)v; return; }
                    dev.AudioEndpointVolume.MasterVolumeLevelScalar = (float)v;
                }
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        // ---------- общий микшер ----------

        public static double GetMaster()
        {
            try { var d = Device(out var en); using (en) using (d) return d.AudioEndpointVolume.MasterVolumeLevelScalar; }
            catch { return 1; }
        }

        public static void SetMaster(double v)
        {
            try { var d = Device(out var en); using (en) using (d) d.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(v, 0, 1); }
            catch (Exception ex) { Log.Write(ex); }
        }

        public static bool GetMasterMute()
        {
            try { var d = Device(out var en); using (en) using (d) return d.AudioEndpointVolume.Mute; }
            catch { return false; }
        }

        public static void SetMasterMute(bool m)
        {
            try { var d = Device(out var en); using (en) using (d) d.AudioEndpointVolume.Mute = m; }
            catch (Exception ex) { Log.Write(ex); }
        }

        public static List<MixerEntry> GetMixer()
        {
            var result = new List<MixerEntry>();
            try
            {
                var dev = Device(out var en);
                using (en) using (dev)
                {
                    foreach (var g in AllSessions(dev).GroupBy(x => x.proc, StringComparer.OrdinalIgnoreCase))
                    {
                        if (g.Key.Equals("MusicDock", StringComparison.OrdinalIgnoreCase)) continue;
                        bool active = false;
                        try { active = g.Any(x => x.sc.State == AudioSessionState.AudioSessionStateActive); } catch { }
                        result.Add(new MixerEntry
                        {
                            Key = g.Key,
                            Name = AppNames.Friendly(g.Key),
                            Volume = g.Max(x => x.sc.SimpleAudioVolume.Volume),
                            Muted = g.All(x => x.sc.SimpleAudioVolume.Mute),
                            Active = active,
                        });
                    }
                }
            }
            catch (Exception ex) { Log.Write(ex); }
            return result.OrderByDescending(x => x.Active).ThenBy(x => x.Name).ToList();
        }

        public static void SetMixerVolume(string key, double v)
        {
            try
            {
                var dev = Device(out var en);
                using (en) using (dev)
                    foreach (var x in AllSessions(dev).Where(x => x.proc.Equals(key, StringComparison.OrdinalIgnoreCase)))
                        x.sc.SimpleAudioVolume.Volume = (float)Math.Clamp(v, 0, 1);
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        public static void SetMixerMute(string key, bool mute)
        {
            try
            {
                var dev = Device(out var en);
                using (en) using (dev)
                    foreach (var x in AllSessions(dev).Where(x => x.proc.Equals(key, StringComparison.OrdinalIgnoreCase)))
                        x.sc.SimpleAudioVolume.Mute = mute;
            }
            catch (Exception ex) { Log.Write(ex); }
        }
    }
}
