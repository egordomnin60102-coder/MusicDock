using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using MusicDock.Core;
using MusicDock.Media;

namespace MusicDock.Views
{
    public partial class WidgetWindow : Window
    {
        readonly MediaHub _hub;
        readonly FlyoutWindow _flyout;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _progTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        IntPtr _hwnd, _evtHook;
        Native.WinEventProc _evtProc;
        ImageSource _lastCover;
        string _lastTitle;
        int _lx = int.MinValue, _ly, _lw, _lh;
        bool _hiddenByFs, _embedded, _cleaned, _down;
        IntPtr _parent;
        const int WidgetHeightDip = 44;

        Action _onHub, _onCfg;

        /// <summary>Окно ещё существует (проводник мог перезапуститься и уничтожить дочернее окно).</summary>
        public bool IsAlive => _hwnd != IntPtr.Zero && Native.IsWindow(_hwnd);
        public event Action Lost;

        static AppSettings S => Cfg.Current;

        public WidgetWindow(MediaHub hub, FlyoutWindow flyout)
        {
            InitializeComponent();
            _hub = hub; _flyout = flyout;

            SourceInitialized += OnSourceInitialized;

            // Подсветка: Enter + MouseMove (на случай, если Enter потерялся при смене окна под курсором)
            Root.MouseEnter += (_, _) => HoverOn();
            Root.MouseMove += (_, _) => HoverOn();
            Root.MouseLeave += (_, _) => { _hover = false; _down = false; Anim.Fade(HoverBg, 0, 120); };
            // Кнопки сами «съедают» нажатие, поэтому по ним плашка не открывается; по остальной площади — открывается
            Root.MouseLeftButtonDown += (_, _) => _down = true;
            Root.MouseLeftButtonUp += (_, _) => { if (_down) { _down = false; _flyout.Toggle(this); } };
            Root.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) Run(a => a.TogglePlayPauseAsync()); };
            Root.MouseWheel += OnWheel;

            BtnPrev.Click += (_, _) => Run(a => a.PreviousAsync());
            BtnPlay.Click += (_, _) => Run(a => a.TogglePlayPauseAsync());
            BtnNext.Click += (_, _) => Run(a => a.NextAsync());
            BtnShuffle.Click += (_, _) => Run(a => a.ToggleShuffleAsync());
            BtnRepeat.Click += (_, _) => Run(a => a.CycleRepeatAsync());
            BtnSettings.Click += (_, _) => ((App)Application.Current).ShowSettings();

            _onHub = () => Dispatcher.BeginInvoke(new Action(Refresh));
            _onCfg = () => Dispatcher.BeginInvoke(new Action(ApplySettings));
            _hub.Changed += _onHub;
            Cfg.Changed += _onCfg;
            Closed += (_, _) => { if (!_cleaned) { _cleaned = true; Unsubscribe(); Lost?.Invoke(); } };
            SystemEvents.UserPreferenceChanged += OnUserPref;
            SystemEvents.DisplaySettingsChanged += OnDisplay;

            _timer.Tick += (_, _) => Tick();
            _progTimer.Tick += (_, _) => UpdateProgress();
            BuildMenu();
            ApplySettings();
        }

        bool _hover;
        void HoverOn()
        {
            if (_hover) return;
            _hover = true;
            Anim.Fade(HoverBg, 1, 90);
        }

        void BuildMenu()
        {
            var m = new ContextMenu();
            var s = new MenuItem { Header = "Настройки" };
            s.Click += (_, _) => ((App)Application.Current).ShowSettings();
            var p = new MenuItem { Header = "Пауза всем" };
            p.Click += (_, _) => _hub.PauseAll();
            var x = new MenuItem { Header = "Выход" };
            x.Click += (_, _) => ((App)Application.Current).ExitApp();
            m.Items.Add(s); m.Items.Add(p); m.Items.Add(x);
            Root.ContextMenu = m;
        }

        void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);

            // Клик по виджету не должен активировать окно
            HwndSource.FromHwnd(_hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x0021) { handled = true; return (IntPtr)3; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
                return IntPtr.Zero;
            });

            _evtProc = (h, ev, hw, o, c, t, tm) => Dispatcher.BeginInvoke(new Action(() => Reposition(false)));
            _evtHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _evtProc, 0, 0, 0);

            TryEmbed();
            Reposition(true);
            _timer.Start();
        }

        void Unsubscribe()
        {
            _hub.Changed -= _onHub;
            Cfg.Changed -= _onCfg;
            SystemEvents.UserPreferenceChanged -= OnUserPref;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            _timer.Stop(); _progTimer.Stop();
        }

        // ---------- Встраивание в панель задач ----------

        /// <summary>Делает виджет дочерним окном панели задач: он живёт в её слое и не прячется под Пуск/Поиск при нажатии Win.</summary>
        bool TryEmbed()
        {
            if (_embedded || !S.EmbedInTaskbar || _hwnd == IntPtr.Zero) return _embedded;
            var tbw = Native.TaskbarHwnd;
            if (tbw == IntPtr.Zero) return false;
            try
            {
                int style = Native.GetWindowLong(_hwnd, Native.GWL_STYLE);
                Topmost = false;
                Native.SetWindowLong(_hwnd, Native.GWL_STYLE, (style & ~Native.WS_POPUP) | Native.WS_CHILD | Native.WS_CLIPSIBLINGS);
                Native.SetParent(_hwnd, tbw);
                if (Native.GetAncestor(_hwnd, Native.GA_PARENT) != tbw)
                {
                    // Не вышло (например, несовместимый DPI-режим) — возвращаем обычное окно поверх всех
                    Native.SetWindowLong(_hwnd, Native.GWL_STYLE, style);
                    Native.SetParent(_hwnd, IntPtr.Zero);
                    Topmost = true;
                    return false;
                }
                _parent = tbw; _embedded = true; _lx = int.MinValue;
                return true;
            }
            catch (Exception ex) { Log.Write(ex); return false; }
        }

        void Unembed()
        {
            if (!_embedded) return;
            try
            {
                Native.SetParent(_hwnd, IntPtr.Zero);
                int st = Native.GetWindowLong(_hwnd, Native.GWL_STYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_STYLE, (st & ~Native.WS_CHILD) | Native.WS_POPUP);
                _embedded = false; _lx = int.MinValue;
                Topmost = true;
                Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        void OnUserPref(object s, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(new Action(ApplySettings));
        void OnDisplay(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(() => Reposition(true)));

        public void Cleanup()
        {
            _cleaned = true;
            Unsubscribe();
            if (_evtHook != IntPtr.Zero) { Native.UnhookWinEvent(_evtHook); _evtHook = IntPtr.Zero; }
        }

        // ---------- Позиционирование ----------

        void Tick()
        {
            if (S.HideInFullscreen)
            {
                bool fs = Native.IsFullscreenBusy();
                if (fs != _hiddenByFs)
                {
                    _hiddenByFs = fs;
                    if (fs) { _flyout.HideNow(); Hide(); }
                    else { Show(); Reposition(true); }
                }
            }
            else if (_hiddenByFs) { _hiddenByFs = false; Show(); Reposition(true); }

            if (!_hiddenByFs) Reposition(false);
        }

        void Reposition(bool force)
        {
            if (_hwnd == IntPtr.Zero || _hiddenByFs || _cleaned) return;
            if (!Native.TryGetTaskbar(out var tb, out var tray, out bool trayOk)) return;

            // Переключатель в настройках / повторная попытка встроить (например, после запуска раньше панели задач)
            if (S.EmbedInTaskbar && !_embedded) TryEmbed();
            else if (!S.EmbedInTaskbar && _embedded) Unembed();
            else if (_embedded && Native.TaskbarHwnd != _parent) { _embedded = false; TryEmbed(); }

            double sc = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int w = (int)Math.Round(S.WidgetWidth * sc);
            int h = Math.Min((int)Math.Round(WidgetHeightDip * sc), tb.Height);
            int gap = (int)Math.Round(S.OffsetX * sc);

            int x;
            switch (S.Anchor)
            {
                case "Center": x = tb.Left + (tb.Width - w) / 2 + gap; break;
                case "Left": x = tb.Left + gap; break;
                default:
                    int trayLeft = trayOk ? tray.Left : tb.Right - (int)Math.Round(S.TrayFallbackWidth * sc);
                    x = trayLeft - w - gap; break;
            }
            // Виджет никогда не выходит за пределы панели задач
            x = Math.Clamp(x, tb.Left, Math.Max(tb.Left, tb.Right - w));
            int y = tb.Top + (tb.Height - h) / 2 + (int)Math.Round(S.OffsetY * sc);

            bool moved = force || x != _lx || y != _ly || w != _lw || h != _lh;
            if (moved) { _lx = x; _ly = y; _lw = w; _lh = h; }

            if (_embedded)
            {
                // Координаты относительно панели задач
                if (moved)
                    Native.SetWindowPos(_hwnd, Native.HWND_TOP, x - tb.Left, y - tb.Top, w, h, Native.SWP_NOACTIVATE);
                else if (Native.GetWindow(_hwnd, 3) != IntPtr.Zero)   // что-то оказалось выше нас среди дочерних окон панели
                    Native.SetWindowPos(_hwnd, Native.HWND_TOP, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            else if (moved)
            {
                Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE);
            }
            else if (Native.IsAbove(Native.TaskbarHwnd, _hwnd))
            {
                // Трогаем Z-порядок только когда панель реально нас перекрыла — иначе пропадает hover
                Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }

        // ---------- Оформление ----------

        static Brush DashMask()
        {
            var g = new GeometryDrawing(Brushes.Black, null, new RectangleGeometry(new Rect(0, 0, 2, 10)));
            var b = new DrawingBrush(g)
            {
                TileMode = TileMode.Tile, Stretch = Stretch.Fill,
                Viewbox = new Rect(0, 0, 3, 10), ViewboxUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 3, 10), ViewportUnits = BrushMappingMode.Absolute,
            };
            b.Freeze();
            return b;
        }

        Effect Glow()
        {
            var c = ((SolidColorBrush)FindResource("AccentBrush")).Color;
            return new DropShadowEffect { Color = c, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.85 };
        }

        void ApplySettings()
        {
            ThemeManager.Apply(this, true);

            var r = new CornerRadius(S.CardRadius);
            Card.CornerRadius = r; HoverBg.CornerRadius = r; Sheen.CornerRadius = r;

            CoverRing.Visibility = S.ShowCover ? Visibility.Visible : Visibility.Collapsed;
            Buttons.Visibility = S.ShowButtons ? Visibility.Visible : Visibility.Collapsed;
            BtnShuffle.Visibility = BtnRepeat.Visibility = S.WidgetExtra ? Visibility.Visible : Visibility.Collapsed;

            ProgressHost.Visibility = S.ProgressStyle == "None" ? Visibility.Collapsed : Visibility.Visible;
            ProgressHost.Height = Math.Clamp(S.ProgressHeight, 1, 8);
            ProgressHost.OpacityMask = S.ProgressStyle == "Dashes" ? DashMask() : null;

            var glow = S.Glow ? Glow() : null;
            CoverRing.Effect = glow;
            BtnPlay.Effect = glow;

            _lastTitle = null;
            Refresh();
            Reposition(true);
        }

        void Refresh()
        {
            var a = _hub.Active;
            var s = a?.Snapshot ?? MediaSnapshot.Empty;
            bool has = a != null && s.HasMedia;

            string title = has ? s.Title : "Ничего не играет";
            string sub = !has ? "MusicDock"
                : (S.ShowArtist && !string.IsNullOrWhiteSpace(s.Artist) ? s.Artist : a.AppName);

            if (title != _lastTitle)
            {
                _lastTitle = title;
                TitleText.Text = title;
                Anim.FadeFromTo(TextHost, 0.2, 1, 140);
            }
            SubText.Text = sub;
            TitleText.Animate = s.IsPlaying;

            BtnPlay.Content = s.IsPlaying ? "\uE769" : "\uE768";
            BtnPlay.IsEnabled = has;
            BtnPrev.IsEnabled = has && s.CanPrev;
            BtnNext.IsEnabled = has && s.CanNext;
            BtnShuffle.IsEnabled = has && s.CanShuffle;
            BtnRepeat.IsEnabled = has && s.CanRepeat;
            BtnRepeat.Content = s.Repeat == 1 ? "\uE8ED" : "\uE8EE";
            Tint(BtnShuffle, s.Shuffle);
            Tint(BtnRepeat, s.Repeat != 0);

            var cover = has ? s.Cover : null;
            if (!ReferenceEquals(cover, _lastCover))
            {
                _lastCover = cover;
                if (cover != null)
                {
                    CoverBox.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
                    CoverGlyph.Visibility = Visibility.Collapsed;
                }
                else
                {
                    CoverBox.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
                    CoverGlyph.Visibility = Visibility.Visible;
                }
                Anim.FadeFromTo(CoverBox, 0.3, 1, 150);
            }

            if (s.IsPlaying && S.ProgressStyle != "None") _progTimer.Start(); else _progTimer.Stop();
            UpdateProgress();
        }

        static void Tint(Control b, bool on)
        {
            if (on) b.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            else b.ClearValue(Control.ForegroundProperty);
        }

        void UpdateProgress()
        {
            var s = _hub.Active?.Snapshot;
            double f = 0;
            if (s != null && s.Duration > TimeSpan.Zero)
                f = Math.Clamp(s.CurrentPosition().TotalSeconds / s.Duration.TotalSeconds, 0, 1);
            double cur = ProgScale.ScaleX;
            bool jump = Math.Abs(f - cur) > 0.03;               // перемотка — быстрый плавный рывок, обычный ход — равномерно
            ProgScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(f, TimeSpan.FromMilliseconds(jump ? 220 : 520))
                { EasingFunction = jump ? new CubicEase { EasingMode = EasingMode.EaseOut } : null });
        }

        // ---------- Управление ----------

        void Run(Func<MediaSource, Task> f)
        {
            var a = _hub.Active;
            if (a == null) return;
            Log.Fire(() => f(a));
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (!S.WheelVolume) return;
            var a = _hub.Active;
            if (a == null) return;
            double v = Math.Clamp(VolumeService.GetVolumeFor(a) + Math.Sign(e.Delta) * 0.02, 0, 1);
            Log.Fire(() => a.SetVolumeAsync(v));
            e.Handled = true;
        }

        public void ToggleFlyout() => _flyout.Toggle(this);
    }
}
