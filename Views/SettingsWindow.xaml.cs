using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MusicDock.Core;
using MusicDock.Media;

namespace MusicDock.Views
{
    public partial class SettingsWindow : Window
    {
        static AppSettings S => Cfg.Current;
        StackPanel P => Host;
        string _section = "general";
        readonly Dictionary<string, RadioButton> _nav = new Dictionary<string, RadioButton>();

        static readonly (string key, string title)[] Sections =
        {
            ("general", "Общие"), ("widget", "Виджет"), ("style", "Стиль"), ("flyout", "Плашка"),
            ("launch", "Быстрый запуск"), ("players", "Плееры"), ("vlc", "VLC"), ("about", "О программе"),
        };

        public SettingsWindow()
        {
            InitializeComponent();
            ThemeManager.Apply(this, false);

            foreach (var (key, title) in Sections)
            {
                var rb = new RadioButton { Content = title, GroupName = "nav", Style = (Style)FindResource("NavItem") };
                string k = key;
                rb.Checked += (_, _) => { _section = k; Build(); };
                Nav.Children.Add(rb);
                _nav[key] = rb;
            }

            BtnClose.Click += (_, _) => Close();
            SourceInitialized += (_, _) => ApplyLook();
            Cfg.Changed += OnCfgChanged;
            Closed += (_, _) => Cfg.Changed -= OnCfgChanged;
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
            // Если окно почему-то не активно (меню трея отняло фокус) — активируем при первом же клике, иначе в полях нельзя печатать
            PreviewMouseDown += (_, _) => EnsureActive();
            ContentRendered += (_, _) => BringToFront();

            _nav["general"].IsChecked = true;
        }

        void OnCfgChanged() => Dispatcher.BeginInvoke(new Action(ApplyLook));

        void ApplyLook()
        {
            ThemeManager.Apply(this, false);
            Backdrop.Apply(this, !Themes.Get(S.Theme).Light, S.Backdrop);
        }

        void Drag(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        void EnsureActive()
        {
            if (IsActive) return;
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            Activate();
        }

        public void BringToFront()
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Topmost = true; Topmost = false;
                Native.ForceForeground(new WindowInteropHelper(this).Handle);
                Activate();
            }
            catch { }
        }

        // ---------- Разделы ----------

        void Build()
        {
            P.Children.Clear();
            SectionTitle.Text = Sections.First(s => s.key == _section).title;
            switch (_section)
            {
                case "general": BuildGeneral(); break;
                case "widget": BuildWidget(); break;
                case "style": BuildStyle(); break;
                case "flyout": BuildFlyout(); break;
                case "launch": BuildLaunch(); break;
                case "players": BuildPlayers(); break;
                case "vlc": BuildVlc(); break;
                default: BuildAbout(); break;
            }
        }

        void BuildGeneral()
        {
            Group("Запуск и поведение");
            Check("Запускать вместе с Windows", StartupService.IsEnabled, v => { S.Autostart = v; StartupService.Set(v); });
            Check("Скрывать виджет в полноэкранных приложениях и играх", () => S.HideInFullscreen, v => S.HideInFullscreen = v);
            Check("Менять громкость колесом мыши над виджетом", () => S.WheelVolume, v => S.WheelVolume = v);

            Group("Несколько источников");
            Check("Ставить остальное на паузу, когда запускаешь новый источник", () => S.ExclusivePlayback, v => S.ExclusivePlayback = v);
            Check("Автоматически переключаться на источник, который начал играть", () => S.AutoFollowPlaying, v => S.AutoFollowPlaying = v);
            Segmented("Источник по умолчанию",
                new[] { "Тот, кто играет", "VLC, если запущен" }, new[] { "Auto", "Vlc" },
                () => S.PreferredSource, v => S.PreferredSource = v);

            Group("Гарнитура и медиаклавиши");
            Check("Перехватывать кнопки гарнитуры / медиаклавиши", () => S.InterceptMediaKeys, v => S.InterceptMediaKeys = v);
            Segmented("Кнопки управляют",
                new[] { "Выбранным источником", "Всегда VLC" }, new[] { "Active", "Vlc" },
                () => S.MediaKeysTarget, v => S.MediaKeysTarget = v);

            Group("Сброс");
            var reset = new Button { Style = (Style)FindResource("PillButton"), Content = "Сбросить все настройки по умолчанию", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            bool armed = false;
            reset.Click += (_, _) =>
            {
                if (!armed) { armed = true; reset.Content = "Нажми ещё раз, чтобы подтвердить"; return; }
                Cfg.ResetToDefaults();
                Build();
            };
            reset.MouseLeave += (_, _) => { if (armed) { armed = false; reset.Content = "Сбросить все настройки по умолчанию"; } };
            P.Children.Add(reset);
        }

        void BuildWidget()
        {
            Group("Положение на панели задач");
            Check("Встроить в панель задач (не пропадает при нажатии Win и Alt+Tab, не перекрывает окна)", () => S.EmbedInTaskbar, v => S.EmbedInTaskbar = v);
            Segmented("Привязка",
                new[] { "Слева от трея", "По центру", "У левого края" }, new[] { "Tray", "Center", "Left" },
                () => S.Anchor, v => S.Anchor = v);
            Slide("Ширина виджета", 160, 480, () => S.WidgetWidth, v => S.WidgetWidth = v, " px");
            Slide("Отступ по горизонтали (от трея — влево)", -400, 400, () => S.OffsetX, v => S.OffsetX = v, " px");
            Slide("Смещение по вертикали", -12, 12, () => S.OffsetY, v => S.OffsetY = v, " px");
            Slide("Ширина трея, если Windows её не сообщила", 120, 600, () => S.TrayFallbackWidth, v => S.TrayFallbackWidth = v, " px");

            Group("Что показывать");
            Check("Обложка", () => S.ShowCover, v => S.ShowCover = v);
            Check("Исполнитель (иначе — название приложения)", () => S.ShowArtist, v => S.ShowArtist = v);
            Check("Кнопки ⏮ ⏯ ⏭", () => S.ShowButtons, v => S.ShowButtons = v);
            Check("Дополнительные кнопки: перемешать и повтор", () => S.WidgetExtra, v => S.WidgetExtra = v);

            Group("Полоска прогресса");
            Segmented("Вид", new[] { "Линия", "Штрихи", "Скрыть" }, new[] { "Line", "Dashes", "None" },
                () => S.ProgressStyle, v => S.ProgressStyle = v);
            Slide("Толщина полоски", 1, 8, () => S.ProgressHeight, v => S.ProgressHeight = v, " px");
        }

        void BuildStyle()
        {
            Group("Тема оформления");
            var wrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
            foreach (var t in Themes.All) wrap.Children.Add(ThemeTile(t));
            P.Children.Add(wrap);

            Group("Детали");
            Slide("Скругление виджета", 0, 22, () => S.CardRadius, v => S.CardRadius = v, " px");
            Check("Неоновое свечение обложки и кнопки Play", () => S.Glow, v => S.Glow = v);
            Segmented("Цвет текста виджета (для темы «Стекло»)",
                new[] { "Авто", "Светлый", "Тёмный" }, new[] { "Auto", "Light", "Dark" },
                () => S.TextColorMode, v => S.TextColorMode = v);

            Group("Акцентный цвет");
            Check("Свой цвет вместо цвета темы", () => S.UseCustomAccent, v => S.UseCustomAccent = v);
            var swatches = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            foreach (var hex in new[] { "#60CDFF", "#D946EF", "#FF4D6D", "#FF9F1C", "#FACC15", "#34D399", "#00F5D4", "#8B5CF6", "#FFFFFF" })
                swatches.Children.Add(Swatch(hex));
            P.Children.Add(swatches);
            Field("Или введи HEX, например #FF3DB8", S.CustomAccent, v =>
            {
                try { ColorConverter.ConvertFromString(v); S.CustomAccent = v; } catch { }
            }, false);
        }

        void BuildFlyout()
        {
            Group("Вид плашки");
            Segmented("Эффект фона", new[] { "Акрил", "Мика", "Без эффекта" }, new[] { "Acrylic", "Mica", "None" },
                () => S.Backdrop, v => S.Backdrop = v);
            Slide("Прозрачность плашки и настроек (меньше — прозрачнее)", 20, 100, () => S.PanelOpacity, v => S.PanelOpacity = v, " %");
            Slide("Размер обложки", 64, 180, () => S.CoverSize, v => S.CoverSize = v, " px");
            Slide("Отступ от панели задач", 4, 40, () => S.FlyoutGap, v => S.FlyoutGap = v, " px");

            Group("Анимации");
            Check("Плавное появление и скрытие", () => S.AnimationsEnabled, v => S.AnimationsEnabled = v);
            Slide("Длительность", 60, 400, () => S.AnimationMs, v => S.AnimationMs = v, " мс");
        }

        void BuildLaunch()
        {
            Group("Кнопки на вкладке «Запуск»");
            P.Children.Add(Note("Название — что показывать. Цель — ссылка (https://…), путь к программе или файлу, либо слово vlc."));

            foreach (var item in S.QuickLaunch.ToList())
            {
                var it = item;
                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBox { Text = it.Name, Style = (Style)FindResource("FieldTextBox"), Margin = new Thickness(0, 0, 6, 0) };
                name.TextChanged += (_, _) => it.Name = name.Text;
                name.LostFocus += (_, _) => Cfg.NotifyChanged();
                var target = new TextBox { Text = it.Target, Style = (Style)FindResource("FieldTextBox"), Margin = new Thickness(0, 0, 6, 0) };
                target.TextChanged += (_, _) => it.Target = target.Text;
                target.LostFocus += (_, _) => Cfg.NotifyChanged();
                var del = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE74D", Width = 32, Height = 32, FontSize = 13 };
                del.Click += (_, _) => { S.QuickLaunch.Remove(it); Cfg.NotifyChanged(); Build(); };

                Grid.SetColumn(target, 1); Grid.SetColumn(del, 2);
                g.Children.Add(name); g.Children.Add(target); g.Children.Add(del);
                P.Children.Add(g);
            }

            var add = new Button { Style = (Style)FindResource("PillButton"), Content = "+ Добавить", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += (_, _) =>
            {
                S.QuickLaunch.Add(new LaunchItem { Name = "Новая", Target = "https://" });
                Cfg.NotifyChanged(); Build();
            };
            P.Children.Add(add);

            var scan = new Button { Style = (Style)FindResource("PillButton"), Content = "Найти установленные плееры", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            var scanRes = new TextBlock { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
            scan.Click += async (_, _) =>
            {
                scanRes.Text = "Ищу…";
                var found = await System.Threading.Tasks.Task.Run(PlayerDiscovery.Scan);
                int added = 0;
                foreach (var f in found)
                    if (!S.QuickLaunch.Any(x => string.Equals(x.Target, f.Target, StringComparison.OrdinalIgnoreCase) || x.Name == f.Name)) { S.QuickLaunch.Add(f); added++; }
                if (added > 0) { Cfg.NotifyChanged(); Build(); }
                else scanRes.Text = found.Count == 0 ? "Ничего не нашёл." : "Всё найденное уже в списке.";
            };
            P.Children.Add(scan);
            P.Children.Add(scanRes);
        }

        void BuildPlayers()
        {
            Group("Что работает само");
            P.Children.Add(Note(
                "Браузеры (YouTube, SoundCloud…), Spotify, Медиаплеер и «Кино и ТВ» из Windows 11, Groove Музыка в Windows 10, iTunes, Telegram и другие программы, " +
                "которые показывают себя в системном управлении мультимедиа, подключаются автоматически."));

            Group("Классические плееры");
            Check("Автоматически находить foobar2000, AIMP, PotPlayer, MPC-HC/BE, Winamp, MusicBee, Windows Media Player и др.", () => S.AutoDetectPlayers, v => S.AutoDetectPlayers = v);
            P.Children.Add(Note("Название берётся из заголовка окна, управление — командами «пауза / дальше / назад». Перемотки у таких плееров нет."));

            Group("Свои программы (скачанные плееры)");
            P.Children.Add(Note("Название — что показывать. Процесс — имя exe без .exe (смотри в диспетчере задач)."));
            foreach (var item in S.ExtraPlayers.ToList())
            {
                var it = item;
                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = MakeBox(it.Name, v => it.Name = v);
                var proc = MakeBox(it.Process, v => it.Process = v);
                name.Margin = new Thickness(0, 0, 6, 0); proc.Margin = new Thickness(0, 0, 6, 0);
                var del = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE74D", Width = 32, Height = 32, FontSize = 13 };
                del.Click += (_, _) => { S.ExtraPlayers.Remove(it); Cfg.NotifyChanged(); Build(); };
                Grid.SetColumn(proc, 1); Grid.SetColumn(del, 2);
                g.Children.Add(name); g.Children.Add(proc); g.Children.Add(del);
                P.Children.Add(g);
            }

            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var add = new Button { Style = (Style)FindResource("PillButton"), Content = "+ Добавить", Margin = new Thickness(0, 0, 8, 0) };
            add.Click += (_, _) => { S.ExtraPlayers.Add(new PlayerItem { Name = "Мой плеер", Process = "" }); Cfg.NotifyChanged(); Build(); };
            var pick = new Button { Style = (Style)FindResource("PillButton"), Content = "Выбрать .exe…" };
            pick.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Выбери программу-плеер", Filter = "Программы|*.exe" };
                if (dlg.ShowDialog(this) == true)
                {
                    string proc = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
                    S.ExtraPlayers.Add(new PlayerItem { Name = proc, Process = proc });
                    if (!S.QuickLaunch.Any(x => string.Equals(x.Target, dlg.FileName, StringComparison.OrdinalIgnoreCase)))
                        S.QuickLaunch.Add(new LaunchItem { Name = proc, Target = dlg.FileName });
                    Cfg.NotifyChanged(); Build();
                }
            };
            row.Children.Add(add); row.Children.Add(pick);
            P.Children.Add(row);
        }

        TextBox MakeBox(string text, Action<string> set)
        {
            var tb = new TextBox { Text = text, Style = (Style)FindResource("FieldTextBox") };
            tb.PreviewMouseLeftButtonDown += (_, _) => { EnsureActive(); };
            tb.TextChanged += (_, _) => set(tb.Text.Trim());
            tb.LostFocus += (_, _) => Cfg.NotifyChanged();
            return tb;
        }

        void BuildVlc()
        {
            Group("Подключение к VLC");
            Check("Управлять VLC через его веб-интерфейс", () => S.VlcEnabled, v => S.VlcEnabled = v);
            Field("Порт (по умолчанию 8080)", S.VlcPort.ToString(), v => { if (int.TryParse(v, out int p) && p > 0 && p < 65536) S.VlcPort = p; }, false, true);
            Field("Пароль веб-интерфейса", S.VlcPassword, v => S.VlcPassword = v, true);

            var result = new TextBlock { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
            var test = new Button { Style = (Style)FindResource("PillButton"), Content = "Проверить подключение", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            test.Click += async (_, _) =>
            {
                result.Text = "Проверяю…";
                var (ok, msg) = await VlcSource.TestAsync();
                result.Text = msg;
                result.Foreground = ok ? Brushes.LightGreen : Brushes.IndianRed;
            };
            P.Children.Add(test);
            P.Children.Add(result);

            Group("Как включить веб-интерфейс в VLC");
            P.Children.Add(Note(
                "1. VLC → Инструменты → Настройки → внизу «Показывать настройки: Все».\n" +
                "2. Интерфейс → Основные интерфейсы → поставь галку «Web».\n" +
                "3. Раскрой «Основные интерфейсы» → «Lua» → поле «Lua HTTP → Пароль» — задай пароль.\n" +
                "4. Сохрани и перезапусти VLC."));
        }

        void BuildAbout()
        {
            Group("MusicDock 1.1");
            P.Children.Add(Note("Настройки хранятся в %AppData%\\MusicDock\\settings.json, журнал ошибок — error.log рядом."));
            var open = new Button { Style = (Style)FindResource("PillButton"), Content = "Открыть папку с настройками", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += (_, _) => Log.Run(() => System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(Cfg.Dir) { UseShellExecute = true }));
            P.Children.Add(open);
        }

        // ---------- Плитки тем и цвета ----------

        UIElement ThemeTile(ThemeDef t)
        {
            var card = new SolidColorBrush(t.CardBg ?? t.FlyoutBg);
            var fg = new SolidColorBrush(t.Fg ?? Colors.White);
            var acc = new SolidColorBrush(t.Accent ?? Color.FromRgb(0x60, 0xCD, 0xFF));
            var play = t.PlayTop != null
                ? (Brush)new LinearGradientBrush(t.PlayTop.Value, t.PlayBottom ?? t.PlayTop.Value, 90)
                : new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255));

            var preview = new Grid();
            preview.Children.Add(new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = play,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0),
            });
            preview.Children.Add(new Border
            {
                Height = 3, CornerRadius = new CornerRadius(2), Background = acc, Width = 54,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 24),
            });
            preview.Children.Add(new TextBlock
            {
                Text = t.Title, Foreground = fg, FontSize = 12, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 6),
            });

            bool selected = S.Theme == t.Key;
            var tile = new Border
            {
                Width = 120, Height = 64, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 10, 10),
                Background = card, Child = preview, Cursor = Cursors.Hand,
                BorderThickness = new Thickness(2),
                BorderBrush = selected ? (Brush)FindResource("AccentBrush") : new SolidColorBrush(Color.FromArgb(0x30, 128, 128, 128)),
            };
            tile.MouseLeftButtonUp += (_, _) =>
            {
                S.Theme = t.Key; S.Glow = t.Glow; S.CardRadius = t.Radius;
                Cfg.NotifyChanged();
                Build();
            };
            return tile;
        }

        UIElement Swatch(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(c),
                Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand,
                BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
            };
            b.MouseLeftButtonUp += (_, _) =>
            {
                S.CustomAccent = hex; S.UseCustomAccent = true;
                Cfg.NotifyChanged(); Build();
            };
            return b;
        }

        // ---------- Помощники ----------

        void Group(string t) => P.Children.Add(new TextBlock
        {
            Text = t, FontSize = 12, FontWeight = FontWeights.SemiBold, Opacity = 0.6,
            Margin = new Thickness(0, 20, 0, 6),
        });

        TextBlock Note(string t) => new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, LineHeight = 19 };

        void Check(string text, Func<bool> get, Action<bool> set)
        {
            var c = new CheckBox
            {
                Style = (Style)FindResource("SwitchCheck"),
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                IsChecked = get(),
            };
            c.Click += (_, _) => { set(c.IsChecked == true); Cfg.NotifyChanged(); };
            P.Children.Add(c);
        }

        void Segmented(string label, string[] names, string[] keys, Func<string> get, Action<string> set)
        {
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 2) };
            row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
            var wrap = new WrapPanel();
            string group = Guid.NewGuid().ToString();
            for (int i = 0; i < names.Length; i++)
            {
                string key = keys[i];
                var rb = new RadioButton
                {
                    Content = names[i], GroupName = group, Style = (Style)FindResource("PillRadio"),
                    IsChecked = get() == key,
                };
                rb.Checked += (_, _) => { if (get() != key) { set(key); Cfg.NotifyChanged(); } };
                wrap.Children.Add(rb);
            }
            row.Children.Add(wrap);
            P.Children.Add(row);
        }

        void Slide(string label, int min, int max, Func<int> get, Action<int> set, string suffix)
        {
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
            var head = new Grid();
            head.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 70, 0) });
            var val = new TextBlock { Text = get() + suffix, HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0.7 };
            head.Children.Add(val);
            row.Children.Add(head);

            var sl = new ClickSlider
            {
                Minimum = min, Maximum = max, Value = Math.Clamp(get(), min, max),
                IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 6, 0, 0),
                Style = (Style)FindResource("FlatSlider"),
            };
            sl.ValueChanged += (_, e) =>
            {
                int v = (int)Math.Round(e.NewValue);
                val.Text = v + suffix;
                if (v != get()) { set(v); Cfg.NotifyChanged(); }
            };
            row.Children.Add(sl);
            P.Children.Add(row);
        }

        /// <summary>Поле ввода: значение сохраняется молча при вводе, применяется при выходе из поля или Enter.</summary>
        void Field(string label, string initial, Action<string> setSilently, bool password, bool digitsOnly = false)
        {
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
            row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
            if (password)
            {
                var pb = new PasswordBox { Password = initial, Style = (Style)FindResource("FieldPassword") };
                pb.PreviewMouseLeftButtonDown += (_, _) => EnsureActive();
                pb.PasswordChanged += (_, _) => setSilently(pb.Password);
                pb.LostFocus += (_, _) => Cfg.NotifyChanged();
                pb.KeyDown += (_, e) => { if (e.Key == Key.Enter) Cfg.NotifyChanged(); };
                row.Children.Add(pb);
            }
            else
            {
                var tb = new TextBox { Text = initial, Style = (Style)FindResource("FieldTextBox") };
                tb.PreviewMouseLeftButtonDown += (_, _) => EnsureActive();
                if (digitsOnly)
                {
                    tb.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
                    DataObject.AddPastingHandler(tb, (_, e) =>
                    {
                        if (e.DataObject.GetData(DataFormats.Text) is string t && !t.All(char.IsDigit)) e.CancelCommand();
                    });
                }
                tb.TextChanged += (_, _) => setSilently(tb.Text.Trim());
                tb.LostFocus += (_, _) => Cfg.NotifyChanged();
                tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) Cfg.NotifyChanged(); };
                row.Children.Add(tb);
            }
            P.Children.Add(row);
        }
    }
}
