using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace MusicDock.Core
{
    public sealed class AppSettings
    {
        public int SettingsVersion { get; set; } = 2;

        // Общие
        public bool Autostart { get; set; } = false;
        public bool HideInFullscreen { get; set; } = true;
        public bool InterceptMediaKeys { get; set; } = true;
        public string MediaKeysTarget { get; set; } = "Active";   // Active | Vlc
        public bool WheelVolume { get; set; } = true;
        public bool AutoFollowPlaying { get; set; } = true;
        public string PreferredSource { get; set; } = "Auto";     // Auto | Vlc

        // Виджет
        public bool EmbedInTaskbar { get; set; } = true;          // виджет — дочернее окно панели задач (не пропадает при Win)
        public string Anchor { get; set; } = "Tray";              // Tray | Center | Left
        public int WidgetWidth { get; set; } = 310;
        public int OffsetX { get; set; } = 8;
        public int OffsetY { get; set; } = 0;
        public int TrayFallbackWidth { get; set; } = 260;
        public bool ShowCover { get; set; } = true;
        public bool ShowArtist { get; set; } = true;
        public bool ShowButtons { get; set; } = true;
        public string TextColorMode { get; set; } = "Auto";       // Auto | Light | Dark

        public string ProgressStyle { get; set; } = "Line";       // Line | Dashes | None
        public int ProgressHeight { get; set; } = 3;
        public bool WidgetExtra { get; set; } = false;            // ⇄ и ⟲ в виджете
        public int CardRadius { get; set; } = 8;

        // Стиль
        public string Theme { get; set; } = "glass";
        public bool Glow { get; set; } = false;
        public bool UseCustomAccent { get; set; } = false;
        public string CustomAccent { get; set; } = "#60CDFF";

        // Плашка
        public bool AnimationsEnabled { get; set; } = true;
        public int AnimationMs { get; set; } = 150;
        public int FlyoutGap { get; set; } = 12;
        public int CoverSize { get; set; } = 104;
        public int PanelOpacity { get; set; } = 85;               // 20..100
        public string Backdrop { get; set; } = "Acrylic";         // Acrylic | Mica | None

        // Запуск музыки
        public bool ExclusivePlayback { get; set; } = true;
        public List<LaunchItem> QuickLaunch { get; set; } = new List<LaunchItem>
        {
            new LaunchItem { Name = "SoundCloud", Target = "https://soundcloud.com" },
            new LaunchItem { Name = "YouTube Music", Target = "https://music.youtube.com" },
            new LaunchItem { Name = "YouTube", Target = "https://www.youtube.com" },
            new LaunchItem { Name = "Spotify", Target = "https://open.spotify.com" },
            new LaunchItem { Name = "VLC", Target = "vlc" },
            new LaunchItem { Name = "Медиаплеер", Target = @"shell:AppsFolder\Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic" },
            new LaunchItem { Name = "Кино и ТВ", Target = @"shell:AppsFolder\Microsoft.ZuneVideo_8wekyb3d8bbwe!Microsoft.ZuneVideo" },
        };

        // Другие плееры (классические программы без системного управления мультимедиа)
        public bool AutoDetectPlayers { get; set; } = true;
        public List<PlayerItem> ExtraPlayers { get; set; } = new List<PlayerItem>();

        // VLC
        public bool VlcEnabled { get; set; } = true;
        public int VlcPort { get; set; } = 8080;
        public string VlcPassword { get; set; } = "";
    }

    public sealed class PlayerItem
    {
        public string Name { get; set; } = "";
        public string Process { get; set; } = "";   // имя процесса без .exe
    }

    public sealed class LaunchItem
    {
        public string Name { get; set; } = "";
        public string Target { get; set; } = "";   // ссылка, путь к exe/файлу или слово "vlc"
    }

    public static class Cfg
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MusicDock");
        static readonly string FilePath = Path.Combine(Dir, "settings.json");
        static Timer _saveTimer;

        public static AppSettings Current { get; private set; } = new AppSettings();
        public static event Action Changed;

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
            catch { Current = new AppSettings(); }
            Migrate();
            _saveTimer = new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
        }

        static void Migrate()
        {
            var c = Current;
            if (c.SettingsVersion < 2)
            {
                if (c.AnimationMs >= 200) c.AnimationMs = 150;           // новые, более быстрые анимации
                if (c.WidgetWidth == 280) c.WidgetWidth = 310;           // место под кнопку настроек
                c.QuickLaunch ??= new List<LaunchItem>();
                foreach (var d in new AppSettings().QuickLaunch)
                    if (!c.QuickLaunch.Exists(x => x.Name == d.Name)) c.QuickLaunch.Add(d);
                c.SettingsVersion = 2;
            }
            c.ExtraPlayers ??= new List<PlayerItem>();
            c.QuickLaunch ??= new List<LaunchItem>();
        }

        /// <summary>Сброс всех настроек к значениям по умолчанию.</summary>
        public static void ResetToDefaults()
        {
            Current = new AppSettings();
            StartupService.Set(false);
            SaveNow();
            Changed?.Invoke();
        }

        /// <summary>Вызывать после изменения Current — применит настройки и сохранит файл (с задержкой).</summary>
        public static void NotifyChanged()
        {
            Changed?.Invoke();
            _saveTimer?.Change(500, Timeout.Infinite);
        }

        public static void SaveNow()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { Log.Write(ex); }
        }
    }

    public static class Log
    {
        public static void Write(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                File.AppendAllText(Path.Combine(Cfg.Dir, "error.log"), $"[{DateTime.Now:u}] {ex}\n\n");
            }
            catch { }
        }

        public static void Run(Action a)
        {
            System.Threading.Tasks.Task.Run(() => { try { a(); } catch (Exception ex) { Write(ex); } });
        }

        public static void Fire(Func<System.Threading.Tasks.Task> f)
        {
            System.Threading.Tasks.Task.Run(async () =>
            {
                try { await f(); } catch (Exception ex) { Write(ex); }
            });
        }
    }
}
