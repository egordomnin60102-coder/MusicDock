using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using MusicDock.Core;

namespace MusicDock.Media
{
    /// <summary>VLC через его встроенный HTTP-интерфейс (localhost). Работает, даже если VLC не умеет SMTC.</summary>
    public sealed class VlcSource : MediaSource
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        string _coverKey; ImageSource _cover; string _state = "stopped";

        public override string Id => "VLC-HTTP";
        public override string AppName => "VLC";

        static string Base => "http://localhost:" + Cfg.Current.VlcPort;

        static HttpRequestMessage Req(string path)
        {
            var r = new HttpRequestMessage(HttpMethod.Get, Base + path);
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + Cfg.Current.VlcPassword));
            r.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
            return r;
        }

        public static async Task<(bool ok, string message)> TestAsync()
        {
            try
            {
                using var resp = await Http.SendAsync(Req("/requests/status.json"));
                if (resp.IsSuccessStatusCode) return (true, "Подключено к VLC ✔");
                if ((int)resp.StatusCode == 401) return (false, "Неверный пароль (401)");
                return (false, "Ошибка: " + (int)resp.StatusCode);
            }
            catch { return (false, "VLC не отвечает. Проверь, что VLC запущен и включён интерфейс Web, порт совпадает."); }
        }

        public void Reset() { Snapshot = MediaSnapshot.Empty; _coverKey = null; _cover = null; }

        static string Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        static bool Bool(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

        static double Num(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

        public async Task<bool> PollAsync()
        {
            try
            {
                string json;
                using (var resp = await Http.SendAsync(Req("/requests/status.json")))
                {
                    if (!resp.IsSuccessStatusCode) { SetEmptyIfNeeded(); return false; }
                    json = await resp.Content.ReadAsStringAsync();
                }

                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                _state = Str(r, "state");
                double time = Num(r, "time"), length = Num(r, "length"), vol = Num(r, "volume");

                string title = "", artist = "", art = "", file = "";
                if (r.TryGetProperty("information", out var info) && info.ValueKind == JsonValueKind.Object &&
                    info.TryGetProperty("category", out var cat) && cat.TryGetProperty("meta", out var meta))
                {
                    title = Str(meta, "title"); artist = Str(meta, "artist");
                    file = Str(meta, "filename"); art = Str(meta, "artwork_url");
                }
                if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileNameWithoutExtension(file);

                string key = title + "|" + artist + "|" + art;
                bool coverChanged = false;
                if (key != _coverKey)
                {
                    _coverKey = key; _cover = null; coverChanged = true;
                    if (!string.IsNullOrEmpty(art))
                    {
                        try
                        {
                            using var cr = await Http.SendAsync(Req("/art"));
                            if (cr.IsSuccessStatusCode)
                                _cover = ImageUtil.FromBytes(await cr.Content.ReadAsByteArrayAsync(), 600);
                        }
                        catch { }
                    }
                }

                var prev = Snapshot;
                bool playing = _state == "playing";
                var pos = TimeSpan.FromSeconds(time);
                var snap = new MediaSnapshot
                {
                    Title = title ?? "",
                    Artist = artist,
                    IsPlaying = playing,
                    Position = pos,
                    Duration = TimeSpan.FromSeconds(Math.Max(0, length)),
                    CanSeek = length > 0,
                    Cover = _cover,
                    Volume = Math.Clamp(vol / 256.0, 0, 1),
                    CanShuffle = true,
                    CanRepeat = true,
                    Shuffle = Bool(r, "random"),
                    Repeat = Bool(r, "repeat") ? 1 : Bool(r, "loop") ? 2 : 0,
                };
                Snapshot = snap;

                bool changed = coverChanged || prev.Title != snap.Title || prev.IsPlaying != snap.IsPlaying ||
                               prev.Duration != snap.Duration || prev.Shuffle != snap.Shuffle || prev.Repeat != snap.Repeat || Math.Abs((prev.CurrentPosition() - pos).TotalSeconds) > 1.5 ||
                               Math.Abs((prev.Volume ?? 0) - (snap.Volume ?? 0)) > 0.01;
                if (changed) RaiseUpdated();
                return true;
            }
            catch
            {
                SetEmptyIfNeeded();
                return false;
            }
        }

        void SetEmptyIfNeeded()
        {
            if (Snapshot != MediaSnapshot.Empty) { Reset(); RaiseUpdated(); }
        }

        async Task SendAsync(string query)
        {
            try { using var r = await Http.SendAsync(Req("/requests/status.json?" + query)); } catch { }
            await Task.Delay(120);
            await PollAsync();
        }

        public override Task TogglePlayPauseAsync() => SendAsync(_state == "stopped" ? "command=pl_play" : "command=pl_pause");
        public override Task PauseAsync() => _state == "playing" ? SendAsync("command=pl_forcepause") : Task.CompletedTask;
        public override Task ToggleShuffleAsync() => SendAsync("command=pl_random");

        public override async Task CycleRepeatAsync()
        {
            int r = Snapshot.Repeat;
            if (r == 0) await SendAsync("command=pl_loop");
            else if (r == 2) { await SendAsync("command=pl_loop"); await SendAsync("command=pl_repeat"); }
            else await SendAsync("command=pl_repeat");
        }

        public override Task NextAsync() => SendAsync("command=pl_next");
        public override Task PreviousAsync() => SendAsync("command=pl_previous");
        public override Task SeekAsync(TimeSpan p) => SendAsync("command=seek&val=" + (int)p.TotalSeconds);
        public override Task SetVolumeAsync(double v) => SendAsync("command=volume&val=" + (int)Math.Round(Math.Clamp(v, 0, 1) * 256));
    }
}
