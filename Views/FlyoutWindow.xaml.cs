using System;
using System.Collections.Generic;
using System.Linq;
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
    public partial class FlyoutWindow : Window
    {
        sealed class MixRow { public ClickSlider S; public Button M; public TextBlock T; public bool Muted; }

        readonly MediaHub _hub;
        readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly DispatcherTimer _seekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        readonly DispatcherTimer _volTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        readonly DispatcherTimer _mixTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        readonly DispatcherTimer _mixFlush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        readonly Dictionary<string, double> _mixPending = new Dictionary<string, double>();
        readonly Dictionary<string, MixRow> _mixRows = new Dictionary<string, MixRow>();
        readonly Dictionary<string, double> _preMute = new Dictionary<string, double>();
        double? _masterPending;

        bool _updating, _closing, _mixUpdating, _modal;
        int _animToken, _tab;
        double _bottomDip;
        DateTime _hideStarted = DateTime.MinValue, _seekGuard = DateTime.MinValue, _openedAt = DateTime.MinValue;
        ImageSource _lastCover;
        OutsideWatcher _watch;
        IntPtr _selfHwnd, _anchorHwnd;
        string _lastSourceId, _sourcesSig, _volSourceId, _mixSig;

        static AppSettings S => Cfg.Current;

        public FlyoutWindow(MediaHub hub)
        {
            InitializeComponent();
            _hub = hub;

            ThemeManager.Apply(this, false);

            SourceInitialized += (_, _) => ApplyLook();
            Deactivated += (_, _) => { if (!_modal) BeginHide(); };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) BeginHide(); };
            SizeChanged += (_, e) =>
            {
                if (IsVisible && !_closing && e.HeightChanged && _bottomDip > 0) Top = _bottomDip - ActualHeight;
            };

            _hub.Changed += () => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible && !_closing) UpdateAll(false); }));
            Cfg.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyLook();
                _sourcesSig = null; _mixSig = null;
                if (IsVisible) { UpdateAll(true); if (_tab == 2) BuildLaunch(); }
            }));

            _tick.Tick += (_, _) => TickUpdate();
            _seekTimer.Tick += (_, _) =>
            {
                _seekTimer.Stop();
                var a = _hub.Active; double v = SeekSlider.Value;
                if (a != null) Log.Fire(() => a.SeekAsync(TimeSpan.FromSeconds(v)));
            };
            _volTimer.Tick += (_, _) =>
            {
                _volTimer.Stop();
                var a = _hub.Active; double v = VolSlider.Value / 100.0;
                if (a != null) Log.Fire(() => a.SetVolumeAsync(v));
            };
            _mixTimer.Tick += (_, _) => RefreshMixer();
            _mixFlush.Tick += (_, _) => FlushMixer();

            SeekSlider.ValueChanged += (_, e) =>
            {
                if (_updating) return;
                _seekGuard = DateTime.UtcNow.AddMilliseconds(1200);
                PosTb.Text = Fmt(TimeSpan.FromSeconds(e.NewValue));
            };
            SeekSlider.Committed += v =>
            {
                _seekGuard = DateTime.UtcNow.AddMilliseconds(1200);
                var a = _hub.Active;
                if (a != null) Log.Fire(() => a.SeekAsync(TimeSpan.FromSeconds(v)));
            };
            VolSlider.WheelEnabled = true; MasterSlider.WheelEnabled = true;
            VolSlider.ValueChanged += (_, e) =>
            {
                VolText.Text = (int)Math.Round(e.NewValue) + "%";
                BtnMute.Content = e.NewValue < 1 ? "\uE74F" : "\uE767";
                if (_updating) return;
                if (!_volTimer.IsEnabled) _volTimer.Start();
            };

            BtnPrev.Click += (_, _) => Run(a => a.PreviousAsync());
            BtnPlay.Click += (_, _) => Run(a => a.TogglePlayPauseAsync());
            BtnNext.Click += (_, _) => Run(a => a.NextAsync());
            BtnShuffle.Click += (_, _) => Run(a => a.ToggleShuffleAsync());
            BtnRepeat.Click += (_, _) => Run(a => a.CycleRepeatAsync());
            BtnMute.Click += (_, _) => ToggleMute();
            BtnAdd.Click += (_, _) => TabLaunch.IsChecked = true;
            BtnPauseAll.Click += (_, _) => _hub.PauseAll();

            // Микшер
            MasterSlider.ValueChanged += (_, e) =>
            {
                MasterText.Text = (int)Math.Round(e.NewValue) + "%";
                if (_mixUpdating) return;
                _masterPending = e.NewValue / 100.0;
                if (!_mixFlush.IsEnabled) _mixFlush.Start();
            };
            BtnMasterMute.Click += (_, _) =>
            {
                bool nowMuted = (string)BtnMasterMute.Content != "\uE74F";
                BtnMasterMute.Content = nowMuted ? "\uE74F" : "\uE767";
                Log.Run(() => VolumeService.SetMasterMute(nowMuted));
            };

            // Запуск
            BtnOpenFile.Click += (_, _) => OpenFile();
            BtnOpenFolder.Click += (_, _) =>
            {
                Log.Run(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)) { UseShellExecute = true }));
                BeginHide();
            };

            TabMusic.Checked += (_, _) => ShowTab(0);
            TabMixer.Checked += (_, _) => ShowTab(1);
            TabLaunch.Checked += (_, _) => ShowTab(2);
            TabMusic.IsChecked = true;

            _selfHwnd = new WindowInteropHelper(this).EnsureHandle();
            _watch = new OutsideWatcher(() => new[] { _selfHwnd, _anchorHwnd }, () => { if (!_modal) BeginHide(); });
        }

        void Run(Func<MediaSource, Task> f)
        {
            var a = _hub.Active;
            if (a != null) Log.Fire(() => f(a));
        }

        void ApplyLook()
        {
            ThemeManager.Apply(this, false);
            var t = Themes.Get(S.Theme);
            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero)
            {
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);
                Backdrop.Apply(this, !t.Light, S.Backdrop);
            }
            CoverRing.Width = CoverRing.Height = Math.Clamp(S.CoverSize, 64, 180);
            var glow = S.Glow
                ? new DropShadowEffect { Color = ((SolidColorBrush)FindResource("AccentBrush")).Color, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.8 }
                : null;
            CoverRing.Effect = glow;
            BtnPlay.Effect = glow;
        }

        // ---------- Показ / скрытие ----------

        public void Toggle(Window anchor)
        {
            if (IsVisible && !_closing) { BeginHide(); return; }
            if (_closing) return;                                         // уже закрывается — не открывать заново
            if ((DateTime.UtcNow - _hideStarted).TotalMilliseconds < 200) return;
            Open(anchor);
        }

        void Open(Window anchor)
        {
            _closing = false;
            _animToken++;
            _openedAt = DateTime.UtcNow;
            UpdateAll(true);

            if (!Native.TryGetTaskbar(out var tb, out _, out _)) return;
            var wh = new WindowInteropHelper(anchor).Handle;
            _anchorHwnd = wh;
            Native.GetWindowRect(wh, out var wr);

            double sc = VisualTreeHelper.GetDpi(anchor).DpiScaleX;
            Shell.Measure(new Size(Width, double.PositiveInfinity));
            double hPx = Shell.DesiredSize.Height * sc, wPx = Width * sc;

            double centerPx = (wr.Left + wr.Right) / 2.0;
            double leftPx = Math.Clamp(centerPx - wPx / 2, tb.Left + 8 * sc, tb.Right - wPx - 12 * sc);
            double bottomPx = tb.Top - S.FlyoutGap * sc;

            _bottomDip = bottomPx / sc;
            Left = leftPx / sc;
            Top = _bottomDip - hPx / sc;
            try
            {
                // панель задач сверху экрана — плашка раскрывается вниз
                var scr = System.Windows.Forms.Screen.FromHandle(wh);
                if (tb.Top <= scr.Bounds.Top + 4 && tb.Bottom < scr.Bounds.Top + scr.Bounds.Height / 2)
                {
                    Top = (tb.Bottom + S.FlyoutGap * sc) / sc;
                    _bottomDip = Top + hPx / sc;
                }
            }
            catch { }

            Body.BeginAnimation(OpacityProperty, null);
            Slide.BeginAnimation(TranslateTransform.YProperty, null);
            Body.Opacity = S.AnimationsEnabled ? 0 : 1;
            Slide.Y = S.AnimationsEnabled ? 14 : 0;

            Show();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            Activate();
            AnimateIn();
            _watch.Start();
            _tick.Start();
            if (_tab == 1) { _mixTimer.Start(); RefreshMixer(); }
        }

        void AnimateIn()
        {
            if (!S.AnimationsEnabled) return;
            var d = TimeSpan.FromMilliseconds(Math.Max(60, S.AnimationMs));
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Math.Max(50, S.AnimationMs * 0.8))));
            Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, d) { EasingFunction = ease });
        }

        void BeginHide()
        {
            if (!IsVisible || _closing) return;
            _closing = true;
            _hideStarted = DateTime.UtcNow;
            _watch.Stop();
            _tick.Stop(); _mixTimer.Stop();
            if (!S.AnimationsEnabled) { FinishHide(); return; }

            int token = ++_animToken;
            var d = TimeSpan.FromMilliseconds(Math.Max(50, S.AnimationMs * 0.55));
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var fade = new DoubleAnimation(0, d) { EasingFunction = ease };
            fade.Completed += (_, _) => { if (token == _animToken) FinishHide(); };
            Body.BeginAnimation(OpacityProperty, fade);
            Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, d) { EasingFunction = ease });
        }

        void FinishHide()
        {
            Hide();
            _closing = false;
            _hideStarted = DateTime.UtcNow;
        }

        public void HideNow()
        {
            if (IsVisible) { _watch.Stop(); _tick.Stop(); _mixTimer.Stop(); FinishHide(); }
        }

        // ---------- Вкладки ----------

        void ShowTab(int i)
        {
            _tab = i;
            PanelMusic.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            PanelMixer.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            PanelLaunch.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
            var p = i == 0 ? (UIElement)PanelMusic : i == 1 ? PanelMixer : PanelLaunch;
            if (S.AnimationsEnabled) Anim.FadeFromTo(p, 0, 1, 110);

            if (i == 1 && IsVisible) { _mixTimer.Start(); RefreshMixer(); } else _mixTimer.Stop();
            if (i == 2) BuildLaunch();
        }

        // ---------- Вкладка «Музыка» ----------

        static string Fmt(TimeSpan t) => t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";

        static void Tint(Control b, bool on)
        {
            if (on) b.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            else b.ClearValue(Control.ForegroundProperty);
        }

        void UpdateAll(bool force)
        {
            var a = _hub.Active;
            var s = a?.Snapshot ?? MediaSnapshot.Empty;
            bool has = a != null && s.HasMedia;
            bool sourceChanged = a?.Id != _lastSourceId;
            _lastSourceId = a?.Id;

            TitleTb.Text = has ? s.Title : "Ничего не играет";
            ArtistTb.Text = has ? s.Artist : "Запусти музыку или видео";
            SourceTb.Text = has ? a.AppName : "";

            BtnPlay.Content = s.IsPlaying ? "\uE769" : "\uE768";
            BtnPlay.IsEnabled = has;
            BtnPrev.IsEnabled = has && s.CanPrev;
            BtnNext.IsEnabled = has && s.CanNext;
            BtnShuffle.IsEnabled = has && s.CanShuffle;
            BtnRepeat.IsEnabled = has && s.CanRepeat;
            BtnRepeat.Content = s.Repeat == 1 ? "\uE8ED" : "\uE8EE";
            Tint(BtnShuffle, s.Shuffle);
            Tint(BtnRepeat, s.Repeat != 0);
            BtnMute.IsEnabled = a != null;

            var cover = has ? s.Cover : null;
            if (force || !ReferenceEquals(cover, _lastCover))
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
                if (!force) Anim.FadeFromTo(CoverBox, 0.3, 1, 220);
            }

            _updating = true;
            SeekSlider.IsEnabled = has && s.CanSeek;
            SeekSlider.Maximum = Math.Max(1, s.Duration.TotalSeconds);
            DurTb.Text = s.Duration > TimeSpan.Zero ? Fmt(s.Duration) : "--:--";
            _updating = false;
            TickUpdate();

            if (a != null && (force || sourceChanged || _volSourceId != a.Id))
            {
                _volSourceId = a.Id;
                double v = VolumeService.GetVolumeFor(a);
                _updating = true;
                VolSlider.Value = Math.Round(v * 100);
                _updating = false;
            }
            VolSlider.IsEnabled = a != null;

            RebuildSources();
        }

        void TickUpdate()
        {
            if (IsVisible && !_closing && !_modal && !IsActive && (DateTime.UtcNow - _openedAt).TotalMilliseconds > 600)
            {
                BeginHide();   // подстраховка: фокус ушёл, а Deactivated не пришёл
                return;
            }
            var a = _hub.Active;
            if (a == null || DateTime.UtcNow < _seekGuard || SeekSlider.IsDragging) return;
            var pos = a.Snapshot.CurrentPosition();
            _updating = true;
            SeekSlider.Value = Math.Min(SeekSlider.Maximum, pos.TotalSeconds);
            PosTb.Text = Fmt(pos);
            _updating = false;
        }

        void ToggleMute()
        {
            var a = _hub.Active;
            if (a == null) return;
            double cur = VolSlider.Value / 100.0;
            if (cur > 0.001) { _preMute[a.Id] = cur; VolSlider.Value = 0; }
            else VolSlider.Value = Math.Round((_preMute.TryGetValue(a.Id, out var p) ? p : 0.5) * 100);
        }

        void RebuildSources()
        {
            var list = _hub.Sources;
            var active = _hub.Active;
            string sig = string.Join("|", list.Select(x => x.Id + ":" + x.Snapshot.Title + ":" + x.Snapshot.IsPlaying)) + "#" + active?.Id;
            if (sig == _sourcesSig) return;
            _sourcesSig = sig;

            SourcesPanel.Children.Clear();
            if (list.Count == 0)
            {
                SourcesPanel.Children.Add(new TextBlock { Text = "Нет активных источников", Opacity = 0.5, FontSize = 12, Margin = new Thickness(2, 2, 0, 4) });
                return;
            }

            var selBrush = (Brush)FindResource("AccentSoftBrush");
            var hoverBrush = (Brush)FindResource("HoverBrush");

            foreach (var src in list)
            {
                bool sel = ReferenceEquals(src, active);
                var s = src.Snapshot;
                var captured = src;

                var toggle = new Button
                {
                    Style = (Style)FindResource("IconButton"),
                    Width = 30, Height = 30, FontSize = 12,
                    Content = s.IsPlaying ? "\uE769" : "\uE768",
                    ToolTip = s.IsPlaying ? "Поставить на паузу" : "Продолжить",
                };
                toggle.Click += (_, _) => Log.Fire(() => captured.TogglePlayPauseAsync());

                var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock { Text = src.AppName, FontSize = 12, FontWeight = FontWeights.SemiBold });
                texts.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(s.Title) ? "—" : s.Title,
                    FontSize = 11, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis,
                });

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(texts, 1);
                grid.Children.Add(toggle); grid.Children.Add(texts);

                var row = new Border
                {
                    Child = grid, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 4, 8, 4),
                    Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand,
                    Background = sel ? selBrush : Brushes.Transparent,
                };
                row.MouseEnter += (_, _) => { if (!sel) row.Background = hoverBrush; };
                row.MouseLeave += (_, _) => { if (!sel) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonUp += (_, _) => _hub.Select(captured);
                SourcesPanel.Children.Add(row);
            }
        }

        // ---------- Вкладка «Микшер» ----------

        async void RefreshMixer()
        {
            try
            {
                var data = await Task.Run(() => (VolumeService.GetMaster(), VolumeService.GetMasterMute(), VolumeService.GetMixer()));
                if (!IsVisible || _tab != 1 || _closing) return;
                ApplyMixer(data.Item1, data.Item2, data.Item3);
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        void ApplyMixer(double master, bool masterMuted, List<MixerEntry> list)
        {
            _mixUpdating = true;
            if (!MasterSlider.IsMouseCaptureWithin) MasterSlider.Value = Math.Round(master * 100);
            BtnMasterMute.Content = masterMuted ? "\uE74F" : "\uE767";

            string sig = string.Join("|", list.Select(x => x.Key));
            if (sig != _mixSig)
            {
                _mixSig = sig;
                _mixRows.Clear();
                MixerPanel.Children.Clear();
                if (list.Count == 0)
                    MixerPanel.Children.Add(new TextBlock { Text = "Нет приложений со звуком", Opacity = 0.5, FontSize = 12, Margin = new Thickness(2, 2, 0, 4) });
                foreach (var e in list) MixerPanel.Children.Add(BuildMixRow(e));
            }
            foreach (var e in list)
            {
                if (!_mixRows.TryGetValue(e.Key, out var row)) continue;
                if (!row.S.IsMouseCaptureWithin) row.S.Value = Math.Round(e.Volume * 100);
                row.T.Text = (int)Math.Round(e.Volume * 100) + "%";
                row.Muted = e.Muted;
                row.M.Content = e.Muted ? "\uE74F" : "\uE767";
            }
            _mixUpdating = false;
        }

        UIElement BuildMixRow(MixerEntry e)
        {
            var row = new MixRow
            {
                S = new ClickSlider { Minimum = 0, Maximum = 100, Style = (Style)FindResource("FlatSlider"), Margin = new Thickness(6, 0, 6, 0), WheelEnabled = true },
                M = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, FontSize = 13, Content = "\uE767" },
                T = new TextBlock { Width = 38, TextAlignment = TextAlignment.Right, FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center },
            };
            string key = e.Key;
            _mixRows[key] = row;

            row.S.ValueChanged += (_, a) =>
            {
                row.T.Text = (int)Math.Round(a.NewValue) + "%";
                if (_mixUpdating) return;
                _mixPending[key] = a.NewValue / 100.0;
                if (!_mixFlush.IsEnabled) _mixFlush.Start();
            };
            row.M.Click += (_, _) =>
            {
                row.Muted = !row.Muted;
                row.M.Content = row.Muted ? "\uE74F" : "\uE767";
                bool m = row.Muted;
                Log.Run(() => VolumeService.SetMixerMute(key, m));
            };

            var name = new TextBlock
            {
                Text = e.Name, Width = 92, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, Opacity = e.Active ? 1 : 0.55,
            };
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(row.S, 1); Grid.SetColumn(row.T, 2); Grid.SetColumn(row.M, 3);
            g.Children.Add(name); g.Children.Add(row.S); g.Children.Add(row.T); g.Children.Add(row.M);
            return g;
        }

        void FlushMixer()
        {
            _mixFlush.Stop();
            var pending = new Dictionary<string, double>(_mixPending);
            _mixPending.Clear();
            var master = _masterPending; _masterPending = null;
            if (pending.Count == 0 && master == null) return;
            Log.Run(() =>
            {
                foreach (var kv in pending) VolumeService.SetMixerVolume(kv.Key, kv.Value);
                if (master != null) VolumeService.SetMaster(master.Value);
            });
        }

        // ---------- Вкладка «Запуск» ----------

        void BuildLaunch()
        {
            LaunchPanel.Children.Clear();
            foreach (var item in S.QuickLaunch.ToList())
            {
                if (string.IsNullOrWhiteSpace(item.Name)) continue;
                var it = item;
                var badge = new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                    Background = (Brush)FindResource("AccentSoftBrush"),
                    Child = new TextBlock
                    {
                        Text = it.Name.Substring(0, 1).ToUpperInvariant(), FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    }
                };
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                sp.Children.Add(badge);
                sp.Children.Add(new TextBlock
                {
                    Text = it.Name, FontSize = 11, Margin = new Thickness(0, 5, 0, 0), TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 82,
                });
                var b = new Button
                {
                    Style = (Style)FindResource("PillButton"), Width = 96, Height = 66,
                    Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(4), Content = sp,
                };
                b.Click += (_, _) => { Launcher.Open(it.Target); BeginHide(); };
                LaunchPanel.Children.Add(b);
            }
        }

        void OpenFile()
        {
            _modal = true;
            try
            {
                var dlg = new OpenFileDialog
                {
                    Title = "Выбери музыку или видео",
                    Filter = "Медиафайлы|*.mp3;*.flac;*.wav;*.m4a;*.ogg;*.opus;*.aac;*.wma;*.mp4;*.mkv;*.webm;*.avi|Все файлы|*.*",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                };
                if (dlg.ShowDialog() == true)
                {
                    Launcher.PlayFile(dlg.FileName);
                    _modal = false;
                    BeginHide();
                    return;
                }
            }
            catch (Exception ex) { Log.Write(ex); }
            _modal = false;
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
        }
    }
}
