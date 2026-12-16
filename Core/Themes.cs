using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace MusicDock.Core
{
    public sealed class ThemeDef
    {
        public string Key, Title;
        public Color? CardBg, CardBorder, Fg, Accent, Accent2, PlayTop, PlayBottom, PlayGlyph, CoverBorder;
        public Color FlyoutBg;
        public bool Light, Glow;
        public int Radius = 8;
    }

    public static class Themes
    {
        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        public static readonly ThemeDef[] All =
        {
            new ThemeDef { Key = "glass", Title = "Стекло", FlyoutBg = C("#1C1C1E"), Radius = 8 },
            new ThemeDef
            {
                Key = "synth", Title = "Синтвейв", CardBg = C("#12041C"), CardBorder = C("#8A2BA8"), Fg = Colors.White,
                Accent = C("#D946EF"), Accent2 = C("#8B5CF6"), PlayTop = C("#FFD34D"), PlayBottom = C("#FF2D87"),
                PlayGlyph = C("#2B0A3D"), CoverBorder = C("#FF3DB8"), FlyoutBg = C("#14031F"), Glow = true, Radius = 10
            },
            new ThemeDef
            {
                Key = "neon", Title = "Неон", CardBg = C("#061218"), CardBorder = C("#0E6A66"), Fg = Colors.White,
                Accent = C("#00F5D4"), Accent2 = C("#00BBF9"), PlayTop = C("#00F5D4"), PlayBottom = C("#00BBF9"),
                PlayGlyph = C("#031017"), CoverBorder = C("#00F5D4"), FlyoutBg = C("#04101A"), Glow = true, Radius = 10
            },
            new ThemeDef
            {
                Key = "sunset", Title = "Закат", CardBg = C("#1D0F0B"), CardBorder = C("#6B2E1A"), Fg = Colors.White,
                Accent = C("#FF9F1C"), Accent2 = C("#FF4D6D"), PlayTop = C("#FFC857"), PlayBottom = C("#FF4D6D"),
                PlayGlyph = C("#2A0F08"), CoverBorder = C("#FF9F1C"), FlyoutBg = C("#1A0C09"), Radius = 12
            },
            new ThemeDef
            {
                Key = "mono", Title = "Моно", CardBg = C("#101010"), CardBorder = C("#333333"), Fg = C("#F2F2F2"),
                Accent = Colors.White, Accent2 = C("#BDBDBD"), PlayTop = Colors.White, PlayBottom = C("#CFCFCF"),
                PlayGlyph = C("#101010"), CoverBorder = C("#555555"), FlyoutBg = C("#0E0E0E"), Radius = 6
            },
            new ThemeDef
            {
                Key = "paper", Title = "Бумага", CardBg = C("#F7F1E8"), CardBorder = C("#D8CBB8"), Fg = C("#2B2420"),
                Accent = C("#C2410C"), Accent2 = C("#F59E0B"), PlayTop = C("#F59E0B"), PlayBottom = C("#C2410C"),
                PlayGlyph = Colors.White, CoverBorder = C("#C2410C"), FlyoutBg = C("#F6EFE4"), Light = true, Radius = 8
            },
        };

        public static ThemeDef Get(string key) => All.FirstOrDefault(t => t.Key == key) ?? All[0];
    }

    public static class ThemeManager
    {
        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Color A(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        // ---------- контраст ----------
        static double Chan(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double Lum(Color c) => 0.2126 * Chan(c.R) + 0.7152 * Chan(c.G) + 0.0722 * Chan(c.B);
        static double Ratio(Color a, Color b)
        {
            double l1 = Lum(a), l2 = Lum(b);
            if (l1 < l2) (l1, l2) = (l2, l1);
            return (l1 + 0.05) / (l2 + 0.05);
        }
        /// <summary>Белый или почти чёрный — что лучше читается на этом фоне.</summary>
        public static Color Contrast(Color bg) => Lum(bg) > 0.28 ? Color.FromRgb(0x14, 0x14, 0x14) : Colors.White;
        static Color Mix(Color a, Color b) => Color.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));

        static Color SystemAccent(bool lightBackground)
        {
            try
            {
                var w = new UISettings().GetColorValue(lightBackground ? UIColorType.Accent : UIColorType.AccentLight2);
                return Color.FromRgb(w.R, w.G, w.B);
            }
            catch { return Color.FromRgb(0x60, 0xCD, 0xFF); }
        }

        /// <summary>Записывает кисти темы в ресурсы окна. widget=true — виджет на панели задач.</summary>
        public static void Apply(FrameworkElement scope, bool widget)
        {
            var s = Cfg.Current;
            var t = Themes.Get(s.Theme);
            bool glassWidget = widget && t.Key == "glass";

            // Фон, на котором лежит текст, и цвет текста — всегда с достаточным контрастом
            Color bg, fg;
            bool lightText = true;
            if (glassWidget)
            {
                lightText = s.TextColorMode == "Light" || (s.TextColorMode == "Auto" && !ThemeHelper.TaskbarIsLight());
                bg = lightText ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
                fg = lightText ? Colors.White : Color.FromRgb(0x1B, 0x1B, 0x1B);
            }
            else
            {
                bg = widget ? (t.CardBg ?? t.FlyoutBg) : t.FlyoutBg;
                fg = t.Fg ?? Contrast(bg);
                if (Ratio(fg, bg) < 4.0) fg = Contrast(bg);
            }
            bool lightBg = Lum(bg) > 0.4;

            Color accent;
            if (s.UseCustomAccent)
            {
                try { accent = (Color)ColorConverter.ConvertFromString(s.CustomAccent); }
                catch { accent = SystemAccent(lightBg); }
            }
            else accent = t.Accent ?? SystemAccent(lightBg);
            Color accent2 = s.UseCustomAccent ? accent : (t.Accent2 ?? accent);

            byte alpha = (byte)(s.Backdrop == "None" ? 255 : Math.Clamp(s.PanelOpacity, 20, 100) * 255 / 100);

            var r = scope.Resources;
            r["FgBrush"] = B(fg);
            r["HoverBrush"] = B(A(fg, 0x22));
            r["TrackBrush"] = B(A(fg, 0x33));
            r["ThumbBrush"] = B(t.Light ? accent : fg);
            r["AccentBrush"] = B(accent);
            r["AccentSoftBrush"] = B(A(accent, 0x3A));
            var progress = new LinearGradientBrush(accent, accent2, 0); progress.Freeze();
            r["ProgressBrush"] = progress;
            r["GearBrush"] = B(glassWidget ? fg : accent);

            // Кнопка Play
            if (t.PlayTop != null)
            {
                Color top = s.UseCustomAccent ? accent : t.PlayTop.Value;
                Color bottom = s.UseCustomAccent ? accent2 : (t.PlayBottom ?? t.PlayTop.Value);
                var g = new LinearGradientBrush(top, bottom, 90); g.Freeze();
                r["PlayBrush"] = g;
                r["PlayGlyphBrush"] = B(Contrast(Mix(top, bottom)));
            }
            else
            {
                r["PlayBrush"] = B(A(fg, 0x26));      // стекло: лёгкая подложка под кнопкой, чтобы она была видна
                r["PlayGlyphBrush"] = B(fg);
            }

            // Карточка виджета
            if (glassWidget)
            {
                // Тонкая подложка: виджет виден и на светлой, и на тёмной панели, и ловит клики
                r["CardBrush"] = B(lightText ? A(Colors.White, 0x14) : A(Colors.Black, 0x0C));
                r["CardBorderBrush"] = B(A(fg, 0x22));
                r["CardSheenBrush"] = Brushes.Transparent;
            }
            else
            {
                r["CardBrush"] = t.CardBg != null ? B(t.CardBg.Value) : Brushes.Transparent;
                if (t.Glow && t.CardBorder != null)
                {
                    var gb = new LinearGradientBrush(A(accent, 0xB0), A(accent2, 0x60), 0); gb.Freeze();
                    r["CardBorderBrush"] = gb;
                }
                else r["CardBorderBrush"] = t.CardBorder != null ? B(t.CardBorder.Value) : Brushes.Transparent;

                if (widget && t.CardBg != null)
                {
                    var sheen = new LinearGradientBrush(A(accent, 0x2C), A(accent2, 0x00), 35); sheen.Freeze();
                    r["CardSheenBrush"] = sheen;
                }
                else r["CardSheenBrush"] = Brushes.Transparent;
            }

            r["CoverBorderBrush"] = B(s.UseCustomAccent ? accent : (t.CoverBorder ?? A(fg, 0x30)));
            r["FlyoutBgBrush"] = B(A(t.FlyoutBg, alpha));

            if (scope is Window w) w.Foreground = B(fg);
            else if (scope is System.Windows.Controls.Control c) c.Foreground = B(fg);
        }
    }
}
