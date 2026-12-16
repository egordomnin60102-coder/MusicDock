using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MusicDock.Core;
using MusicDock.Media;
using MusicDock.Views;

namespace MusicDock
{
    public partial class App : Application
    {
        Mutex _mutex;
        System.Windows.Forms.NotifyIcon _tray;
        MediaHub _hub;
        FlyoutWindow _flyout;
        WidgetWindow _widget;
        MediaKeyHook _keys;
        SettingsWindow _settings;
        DispatcherTimer _watchdog;

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _mutex = new Mutex(true, "MusicDock.SingleInstance.7F3A1C", out bool isNew);
            if (!isNew) { Shutdown(); return; }

            DispatcherUnhandledException += (_, a) => { Log.Write(a.Exception); a.Handled = true; };

            try
            {
                Cfg.Load();

                _hub = new MediaHub();
                _flyout = new FlyoutWindow(_hub);
                CreateWidget();

                // Если проводник перезапустился и уничтожил дочернее окно — создаём виджет заново
                _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                _watchdog.Tick += (_, _) => { if (_widget == null || !_widget.IsAlive) CreateWidget(); };
                _watchdog.Start();

                BuildTray();

                _keys = new MediaKeyHook(_hub);
                _keys.Install();

                await _hub.StartAsync();
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        void CreateWidget()
        {
            try
            {
                if (_widget != null) { try { _widget.Cleanup(); } catch { } _widget = null; }
                if (Native2.TaskbarMissing) return;     // панель задач ещё не появилась — повторим по таймеру
                var w = new WidgetWindow(_hub, _flyout);
                w.Lost += () => Dispatcher.BeginInvoke(new Action(() => { if (_widget == w) _widget = null; }));
                _widget = w;
                w.Show();
            }
            catch (Exception ex) { Log.Write(ex); _widget = null; }
        }

        void BuildTray()
        {
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = LoadIcon(),
                Text = "MusicDock",
                Visible = true,
                ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip(),
            };
            _tray.ContextMenuStrip.Items.Add("Открыть плеер", null, (_, _) => _widget?.ToggleFlyout());
            _tray.ContextMenuStrip.Items.Add("Настройки", null, (_, _) => ShowSettings());
            _tray.ContextMenuStrip.Items.Add("-");
            _tray.ContextMenuStrip.Items.Add("Выход", null, (_, _) => ExitApp());
            _tray.MouseClick += (_, a) =>
            {
                if (a.Button == System.Windows.Forms.MouseButtons.Left) _widget?.ToggleFlyout();
            };
        }

        static System.Drawing.Icon LoadIcon()
        {
            try
            {
                var sri = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
                return new System.Drawing.Icon(sri.Stream);
            }
            catch { return System.Drawing.SystemIcons.Application; }
        }

        public void ShowSettings()
        {
            _flyout?.HideNow();
            if (_settings != null) { _settings.BringToFront(); return; }
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
            _settings.BringToFront();

            // Меню трея закрывается уже после обработчика и может отнять фокус у окна — возвращаем его несколько раз
            int n = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            t.Tick += (_, _) => { if (_settings == null || ++n > 4) { t.Stop(); return; } _settings.BringToFront(); };
            t.Start();
        }

        public void ExitApp()
        {
            try
            {
                Cfg.SaveNow();
                _keys?.Dispose();
                _watchdog?.Stop();
                _widget?.Cleanup();
                if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
                _hub?.Dispose();
            }
            catch (Exception ex) { Log.Write(ex); }
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }

    internal static class Native2
    {
        public static bool TaskbarMissing => MusicDock.Core.Native.TaskbarHwnd == IntPtr.Zero;
    }
}
