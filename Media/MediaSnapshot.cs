using System;
using System.Windows.Media;

namespace MusicDock.Media
{
    public sealed class MediaSnapshot
    {
        public static readonly MediaSnapshot Empty = new MediaSnapshot();

        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public bool IsPlaying { get; init; }
        public bool CanSeek { get; init; }
        public bool CanNext { get; init; } = true;
        public bool CanPrev { get; init; } = true;
        public bool CanShuffle { get; init; }
        public bool CanRepeat { get; init; }
        public bool Shuffle { get; init; }
        public int Repeat { get; init; }            // 0 — нет, 1 — трек, 2 — список
        public TimeSpan Position { get; init; }
        public TimeSpan Duration { get; init; }
        public DateTime Stamp { get; init; } = DateTime.UtcNow;
        public double Rate { get; init; } = 1.0;
        public ImageSource Cover { get; init; }
        public double? Volume { get; init; }

        public bool HasMedia => !string.IsNullOrWhiteSpace(Title) || Duration > TimeSpan.Zero;

        public TimeSpan CurrentPosition()
        {
            var p = Position;
            if (IsPlaying) p += TimeSpan.FromSeconds((DateTime.UtcNow - Stamp).TotalSeconds * Rate);
            if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
            if (p < TimeSpan.Zero) p = TimeSpan.Zero;
            return p;
        }

        /// <summary>Копия с новой позицией (мгновенная реакция интерфейса после перемотки).</summary>
        public MediaSnapshot WithPosition(TimeSpan pos) => new MediaSnapshot
        {
            Title = Title, Artist = Artist, IsPlaying = IsPlaying, CanSeek = CanSeek, CanNext = CanNext, CanPrev = CanPrev,
            CanShuffle = CanShuffle, CanRepeat = CanRepeat, Shuffle = Shuffle, Repeat = Repeat,
            Position = pos, Duration = Duration, Stamp = DateTime.UtcNow, Rate = Rate, Cover = Cover, Volume = Volume,
        };
    }
}
