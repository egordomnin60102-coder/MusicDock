using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MusicDock.Views
{
    public static class Anim
    {
        public static void Fade(UIElement e, double to, int ms)
        {
            e.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        public static void FadeFromTo(UIElement e, double from, double to, int ms)
        {
            e.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    /// <summary>Строка, которая плавно прокручивается туда-обратно, если не помещается.</summary>
    public sealed class MarqueeText : Border
    {
        readonly Canvas _canvas = new Canvas();
        readonly TextBlock _tb = new TextBlock { TextWrapping = TextWrapping.NoWrap };
        readonly TranslateTransform _tt = new TranslateTransform();
        bool _animate = true;

        public MarqueeText()
        {
            ClipToBounds = true;
            Child = _canvas;
            _canvas.Children.Add(_tb);
            _tb.RenderTransform = _tt;
            SizeChanged += (_, _) => Restart();
        }

        public string Text
        {
            get => _tb.Text;
            set { if (_tb.Text == value) return; _tb.Text = value; Restart(); }
        }

        public double TextSize { get => _tb.FontSize; set { _tb.FontSize = value; Restart(); } }
        public FontWeight TextWeight { get => _tb.FontWeight; set => _tb.FontWeight = value; }

        public bool Animate
        {
            get => _animate;
            set { if (_animate == value) return; _animate = value; Restart(); }
        }

        void Restart()
        {
            _tt.BeginAnimation(TranslateTransform.XProperty, null);
            _tt.X = 0;
            if (!_animate) return;

            _tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double tw = _tb.DesiredSize.Width, cw = ActualWidth;
            if (cw <= 0 || tw <= cw + 1) return;

            double over = tw - cw + 6;
            double scroll = over / 35.0;
            var a = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            double t = 0;
            void K(double v, double time) =>
                a.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time))));
            K(0, 0); t = 2; K(0, t);
            t += scroll; K(-over, t);
            t += 1.5; K(-over, t);
            t += 0.6; K(0, t);
            Timeline.SetDesiredFrameRate(a, 30);
            _tt.BeginAnimation(TranslateTransform.XProperty, a);
        }
    }
}
