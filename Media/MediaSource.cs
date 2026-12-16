using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MusicDock.Media
{
    public abstract class MediaSource : IDisposable
    {
        public abstract string Id { get; }
        public abstract string AppName { get; }
        /// <summary>Имя процесса для микшера громкости (если не совпадает с Id).</summary>
        public virtual string ProcessKey => null;
        /// <summary>Вызывается часто (≈3 раза в секунду) — для программного повтора.</summary>
        public virtual void TickFast() { }

        volatile MediaSnapshot _snapshot = MediaSnapshot.Empty;
        public MediaSnapshot Snapshot { get => _snapshot; protected set => _snapshot = value; }

        public event Action Updated;
        protected void RaiseUpdated() => Updated?.Invoke();

        public abstract Task TogglePlayPauseAsync();
        public abstract Task NextAsync();
        public abstract Task PreviousAsync();
        public abstract Task SeekAsync(TimeSpan position);
        public abstract Task SetVolumeAsync(double volume01);
        public abstract Task PauseAsync();
        public virtual Task ToggleShuffleAsync() => Task.CompletedTask;
        public virtual Task CycleRepeatAsync() => Task.CompletedTask;

        public virtual void Dispose() { }
    }

    public static class AppNames
    {
        static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = "Chrome", ["msedge"] = "Edge", ["edge"] = "Edge", ["firefox"] = "Firefox",
            ["opera"] = "Opera", ["brave"] = "Brave", ["vivaldi"] = "Vivaldi", ["yandex"] = "Яндекс Браузер",
            ["vlc"] = "VLC", ["spotify"] = "Spotify", ["telegram"] = "Telegram", ["soundvibe"] = "SoundVibe",
            ["zunemusic"] = "Media Player", ["mediaplayer"] = "Media Player", ["yandexmusic"] = "Яндекс Музыка",
        };

        /// <summary>Нормализует AppUserModelId: "Chrome", "Spotify.exe", "Pkg_xxx!App" → строчное имя.</summary>
        public static string Clean(string id)
        {
            var s = id ?? "";
            int i = s.LastIndexOf('!');
            if (i >= 0) s = s.Substring(i + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s.ToLowerInvariant();
        }

        public static string Friendly(string id)
        {
            var c = Clean(id);
            foreach (var kv in Map)
                if (c.Contains(kv.Key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            if (c.Length == 0) return "Неизвестно";
            return char.ToUpperInvariant(c[0]) + c.Substring(1);
        }
    }
}
