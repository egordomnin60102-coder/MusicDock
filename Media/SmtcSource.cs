using System;
using System.Threading.Tasks;
using System.Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using MusicDock.Core;

namespace MusicDock.Media
{
    /// <summary>Источник на базе системных медиа-сеансов Windows (браузеры, Spotify, плееры и т.д.).</summary>
    public sealed class SmtcSource : MediaSource
    {
        readonly GlobalSystemMediaTransportControlsSession _s;
        readonly object _lk = new object();
        bool _running, _again, _disposed, _recheck;
        string _coverKey; ImageSource _cover; int _coverHash, _prevHash;
        DateTime _coverKeyAt = DateTime.MinValue, _lastCoverFetch = DateTime.MinValue;
        TimeSpan _start;
        bool _nativeRepeat, _nextEnabled, _prevEnabled;
        int _soft;                                  // программный повтор (0 — нет, 1 — трек), если источник сам не умеет
        DateTime _lastSoft = DateTime.MinValue;

        public override string Id { get; }
        public override string AppName { get; }

        public SmtcSource(GlobalSystemMediaTransportControlsSession session)
        {
            _s = session;
            Id = session.SourceAppUserModelId;
            AppName = AppNames.Friendly(Id);
            session.MediaPropertiesChanged += (_, _) => Kick();
            session.PlaybackInfoChanged += (_, _) => Kick();
            session.TimelinePropertiesChanged += (_, _) => Kick();
            Kick();
        }

        void Kick()
        {
            if (_disposed) return;
            lock (_lk)
            {
                if (_running) { _again = true; return; }
                _running = true; _again = false;
            }
            _ = Loop();
        }

        async Task Loop()
        {
            while (true)
            {
                try { await RefreshOnce(); RaiseUpdated(); }
                catch (Exception) { /* сеанс мог закрыться */ }

                // Браузеры часто обновляют обложку позже названия — перепроверяем несколько секунд
                if (_recheck && !_disposed) _ = Task.Delay(700).ContinueWith(_ => Kick());

                lock (_lk)
                {
                    if (!_again) { _running = false; return; }
                    _again = false;
                }
            }
        }

        async Task RefreshOnce()
        {
            var props = await _s.TryGetMediaPropertiesAsync();
            var pb = _s.GetPlaybackInfo();
            var tl = _s.GetTimelineProperties();

            string title = props?.Title ?? "";
            string artist = props?.Artist ?? "";
            if (string.IsNullOrEmpty(artist)) artist = props?.AlbumArtist ?? "";
            string key = title + "|" + artist + "|" + (props?.AlbumTitle ?? "");

            if (key != _coverKey)
            {
                _prevHash = _coverHash;              // запоминаем обложку прошлого трека, чтобы не показать её снова
                _coverKey = key; _cover = null; _coverHash = 0;
                _coverKeyAt = DateTime.UtcNow; _lastCoverFetch = DateTime.MinValue;
            }

            var now = DateTime.UtcNow;
            double age = (now - _coverKeyAt).TotalSeconds;
            _recheck = false;
            if (props?.Thumbnail != null)
            {
                double since = (now - _lastCoverFetch).TotalMilliseconds;
                bool due = _cover == null ? since > 400 : (age < 8 && since > 1200);
                if (due)
                {
                    _lastCoverFetch = now;
                    var (img, hash) = await LoadCover(props.Thumbnail);
                    bool stale = _prevHash != 0 && hash == _prevHash && age < 2.5;   // всё ещё картинка предыдущего трека
                    if (img != null && !stale && hash != _coverHash) { _cover = img; _coverHash = hash; }
                }
                _recheck = age < 8;
            }
            else { _cover = null; _coverHash = 0; }

            _start = tl.StartTime;
            var dur = tl.EndTime - tl.StartTime;
            if (dur < TimeSpan.Zero) dur = TimeSpan.Zero;
            var pos = tl.Position - tl.StartTime;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            var lu = tl.LastUpdatedTime;
            var stamp = lu.Year < 2000 ? DateTime.UtcNow : lu.UtcDateTime;
            if (stamp > DateTime.UtcNow) stamp = DateTime.UtcNow;

            bool playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            _nextEnabled = pb.Controls.IsNextEnabled;
            _prevEnabled = pb.Controls.IsPreviousEnabled;
            _nativeRepeat = pb.Controls.IsRepeatEnabled;
            int repeat = !_nativeRepeat ? _soft
                       : pb.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track ? 1
                       : pb.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.List ? 2 : 0;

            Snapshot = new MediaSnapshot
            {
                Title = title,
                Artist = artist,
                IsPlaying = playing,
                Position = pos,
                Duration = dur,
                Stamp = stamp,
                Rate = pb.PlaybackRate ?? 1.0,
                CanSeek = dur > TimeSpan.Zero,
                // Кнопки активны всегда: если источник не умеет — работает запасной вариант
                CanNext = true,
                CanPrev = true,
                CanShuffle = pb.Controls.IsShuffleEnabled,
                CanRepeat = _nativeRepeat || dur > TimeSpan.Zero,
                Shuffle = pb.IsShuffleActive ?? false,
                Repeat = repeat,
                Cover = _cover,
            };
        }

        static async Task<(ImageSource, int)> LoadCover(IRandomAccessStreamReference thumb)
        {
            try
            {
                using var rs = await thumb.OpenReadAsync();
                if (rs.Size == 0) return (null, 0);
                var reader = new DataReader(rs.GetInputStreamAt(0));
                await reader.LoadAsync((uint)rs.Size);
                var bytes = new byte[rs.Size];
                reader.ReadBytes(bytes);
                int h = unchecked((int)2166136261);
                int step = Math.Max(1, bytes.Length / 4096);
                for (int i = 0; i < bytes.Length; i += step) h = unchecked((h ^ bytes[i]) * 16777619);
                h = unchecked(h * 31 + bytes.Length);
                if (h == 0) h = 1;
                return (ImageUtil.FromBytes(bytes, 600), h);
            }
            catch { return (null, 0); }
        }

        public override async Task TogglePlayPauseAsync()
        {
            bool ok = await _s.TryTogglePlayPauseAsync();
            if (!ok)
            {
                if (Snapshot.IsPlaying) await _s.TryPauseAsync(); else await _s.TryPlayAsync();
            }
            Kick();
        }

        async Task SeekRaw(TimeSpan position)
        {
            try { await _s.TryChangePlaybackPositionAsync((_start + position).Ticks); } catch { }
        }

        /// <summary>Дальше: следующий трек; если источник не умеет — перематываем в конец (ролик/трек завершается).</summary>
        public override async Task NextAsync()
        {
            bool ok = false;
            try { if (_nextEnabled) ok = await _s.TrySkipNextAsync(); } catch { }
            if (!ok)
            {
                var s = Snapshot;
                if (s.Duration > TimeSpan.Zero)
                {
                    await SeekRaw(s.Duration - TimeSpan.FromMilliseconds(400));
                    try { await _s.TryPlayAsync(); } catch { }
                }
                else { try { await _s.TrySkipNextAsync(); } catch { } }
            }
            Kick();
        }

        /// <summary>Назад: в начале трека — предыдущий; позже (или если не умеет) — перемотка на начало.</summary>
        public override async Task PreviousAsync()
        {
            bool ok = false;
            var s = Snapshot;
            try { if (_prevEnabled && s.CurrentPosition().TotalSeconds < 4) ok = await _s.TrySkipPreviousAsync(); } catch { }
            if (!ok)
            {
                if (s.Duration > TimeSpan.Zero) await SeekRaw(TimeSpan.Zero);
                else { try { await _s.TrySkipPreviousAsync(); } catch { } }
            }
            Kick();
        }

        public override async Task SeekAsync(TimeSpan position)
        {
            Snapshot = Snapshot.WithPosition(position);      // интерфейс не «откатывается» назад
            RaiseUpdated();
            await SeekRaw(position);
            Kick();
        }

        public override async Task PauseAsync() { await _s.TryPauseAsync(); Kick(); }

        public override async Task ToggleShuffleAsync()
        {
            await _s.TryChangeShuffleActiveAsync(!Snapshot.Shuffle);
            Kick();
        }

        public override async Task CycleRepeatAsync()
        {
            if (!_nativeRepeat)
            {
                _soft = _soft == 0 ? 1 : 0;                  // программный повтор трека
                Kick();
                return;
            }
            var next = Snapshot.Repeat == 0 ? global::Windows.Media.MediaPlaybackAutoRepeatMode.List
                     : Snapshot.Repeat == 2 ? global::Windows.Media.MediaPlaybackAutoRepeatMode.Track
                     : global::Windows.Media.MediaPlaybackAutoRepeatMode.None;
            await _s.TryChangeAutoRepeatModeAsync(next);
            Kick();
        }

        public override void TickFast()
        {
            if (_disposed || _nativeRepeat || _soft != 1) return;
            var s = Snapshot;
            if (s.Duration <= TimeSpan.Zero) return;
            var pos = s.CurrentPosition();
            bool nearEnd = pos >= s.Duration - TimeSpan.FromMilliseconds(s.IsPlaying ? 700 : 250);
            if (!nearEnd || (DateTime.UtcNow - _lastSoft).TotalSeconds < 3) return;
            _lastSoft = DateTime.UtcNow;
            Log.Fire(async () =>
            {
                await SeekRaw(TimeSpan.Zero);
                try { await _s.TryPlayAsync(); } catch { }
                Kick();
            });
        }

        public override Task SetVolumeAsync(double v)
        {
            VolumeService.SetVolumeFor(this, v);
            return Task.CompletedTask;
        }

        public override void Dispose() { _disposed = true; }
    }
}
